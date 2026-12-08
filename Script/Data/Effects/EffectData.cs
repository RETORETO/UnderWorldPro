using Godot;
using Godot.Collections;
using Script.Enums;

namespace Script.Data.Effects
{
    /// <summary>
    /// 通用效果数据结构（EffectData）。
    /// 设计目标：统一承载"持续效果 / 角色·附属触发与激活效果 / 事务卡打出结算"三类数据，
    /// 作为效果引擎的纯数据层（schema）。各动作原语的执行器（EffectActionResolver）后续逐个补全，
    /// 未实现的动作在结构中仅是枚举/字符串值，不影响本数据结构定稿。
    ///
    /// 数据来源：基于 Card.xml 全量聚类（见《效果类型清单.md》）与 JC001~JC013 人工转写样例。
    /// </summary>

    // ==================== 枚举定义 ====================

    /// <summary>触发对来源卡暗藏（背面朝上）状态的要求（核心需求：暗藏潜伏机制）。
    ///  FaceUp    （默认）：仅当来源卡正面朝上（非暗藏）时可触发——常规触发，暗藏时跳过；
    ///  CovertOnly：仅当来源卡背面朝上（暗藏/IsCovert=true）时可触发——"暗藏专属触发"，正面朝上反而不触发；
    ///  Either    ：无论正面/暗藏均可触发（极少数全状态生效的效果）。
    /// </summary>
    public enum CovertTriggerMode { FaceUp, CovertOnly, Either }

    /// <summary>
    /// 效果时机/触发源。一个枚举承载四类语义（历史演进的自然结果），按性质分组如下：
    ///
    /// 【B组·持续/静止】不入堆叠、不授出/结算，注册表常驻：
    ///   Continuous（持续效果）、Static（静止/禁止规则约束）。
    ///
    /// 【C组·激活能力】玩家主动发动，需费用/优先权/门槛，发动后进堆叠结算：
    ///   CharacterActivated（角色激活）、AttachmentActivated（附属激活）、CouncilActivated（秘社激活）。
    ///
    /// 【C组·触发时机】事件被动触发，经 GameEventBus 广播 → TriggerRegistry 收集 → 入堆叠：
    ///   EnterTrigger（进场）、UncoverTrigger（现身）、ManeuverTrigger（机动）、
    ///   以及下方所有 OnXxx 总线扩展时机（OnCardPlayed/OnCardDied/OnAreaWon/.../OnCombatWon）。
    ///
    /// 【F组·打出结算】事务卡打出即结算，完即入墓地：
    ///   OnSorceryCast（事务打出）。当前走 ResolveSorcery 专属路径，未接总线（见该条 TODO）。
    ///
    /// 注：本枚举值顺序一经发布须保持稳定（新增值追加末尾），详见下方"总线扩展时机"注释块。
    /// </summary>
    public enum EffectTiming
    {
        Continuous,            // 持续效果（B组）：入注册表，按位置实时增删，不入堆叠
        Static,                // 静止/禁止效果（B组衍生，D19-⑤）：常驻规则约束（如不能被装备结附），置位 StaticFlags，不入堆叠、不授出能力
        EnterTrigger,          // 进场触发（C组）
        UncoverTrigger,        // 现身触发（C组）
        CharacterActivated,    // 角色激活能力（C组）
        AttachmentActivated,   // 附属激活能力（C组）
        ManeuverTrigger,       // 机动触发（C组，玩家可选，非强制）
        OnSorceryCast,         // 事务卡打出结算（F组）：打出即结算，完即入墓地。
                               // TODO（命名/架构）：本时机当前走 ResolveSorcery 专属路径，未接入 GameEventBus 总线触发——
                               // 若需"反应类时机（如 OnCardPlayed）能响应事务打出"，须后续接入总线（见 EffectEngine.ResolveSorcery）。
        OnCardPlayed,          // 反应触发：当任意卡被打出时，旁观者卡触发（如 XG01 打出事务牌时抓牌）
        OnTurnEnded,           // 回合结束触发：结束步骤（EndCleanup）广播，此时堆叠仍可结算

        // ============================================================
        // 下方为"监听总线扩展时机"——全部追加自 2026-08-05 总线补全批次。
        // 约束：新增时机一律追加在末尾，禁止在中间插入。
        // 原因：即使 EffectData 不序列化进 .tres，EffectTiming 仍可能以整数形式出现在其他资源、
        //      保存数据、网络同步或调试日志中；保持顺序稳定可避免潜在不一致。
        // 每个时机都对应 GameEvent 中同名/同义事件，由 TriggerRegistry.EventToTiming 登记映射。
        // 触点 Emit 现状见各条注释："【已接】"= 业务点已调用 GameEventBus.Emit；
        //                         "【待接】"= 枚举与映射已就绪，待对应业务点补 Emit（不影响编译与现有流程）。
        // ============================================================

        /// <summary>反应触发：当任意卡牌死亡（进入墓地）时，旁观者卡触发。对应 GameEvent.OnCardDied。
        /// 覆盖卡文："死亡触发"（全卡 ~20 对简繁样例）。典型如死亡时打 X 伤害、死亡时抽牌、死亡时放置指示物。
        /// 【待接】触点：CardManager.HandleInstanceDeath 处死亡判定后调用 GameEventBus.Emit(OnCardDied, ctx)。
        /// 注意：与 OnCardLeft 区分——OnCardDied 仅指进墓地的死亡，OnCardLeft 含回手/封印移除等离场。</summary>
        OnCardDied,

        /// <summary>触发：当某地区（对抗区域）被一方赢取时广播。对应 GameEvent.OnAreaWon。
        /// 覆盖卡文："赢取触发"（全卡 ~29 对样例）。典型如赢取地区时抓牌、赢取时放置指示物、赢取时造成创伤。
        /// 【已接】触点：`AreaManager.TryStartAreaWin`——**赢取地区流程第1步**（先手获行动权、双方可快速行动）：
        /// 先把 `StackEntry{Kind=AreaWon}` 入栈（该条目的优先权窗口就是第1步），**随即**广播本事件 ⇒
        /// 收集到的触发入堆叠在该条目**之上**（"赢取地区效果永远在堆叠底部"）⇒ 触发先结算，之后才走
        /// 步骤2 计分 / 步骤3 区内卡归位 / 步骤4 换新地区。用户口径 2026-10-21："广播就是在第一步…并且第一步结算完才会进入第二步"。</summary>
        OnAreaWon,

        /// <summary>触发：当回合开始时广播（准备步骤/开始步骤）。对应 GameEvent.OnTurnStarted。
        /// 覆盖卡文："准备步骤强制触发"（全卡 ~39 对样例）、"开始步骤"。典型如回合开始抓牌、回合开始放置指示物。
        /// 【待接】触点：TurnManager.NextTurn 推进到新回合的"开始"节点后调用 GameEventBus.Emit(OnTurnStarted, ctx)。
        /// 与 OnTurnEnded 成对，构成回合生命周期两端的监听点。</summary>
        OnTurnStarted,

        /// <summary>反应触发：当本角色/玩家抓牌（抽牌）时，旁观者卡触发。对应 GameEvent.OnDraw。
        /// 覆盖卡文："当你抓牌时""抓牌触发"（全卡"抓牌" ~18 处）。典型如抓牌时额外放置指示物、抓牌上限相关。
        /// 【待接】触点：EffectEngine.Instance.Draw（抽牌动作原语）执行后调用 GameEventBus.Emit(OnDraw, ctx)。
        /// 区别于 OnCardPlayed（打牌）：抓牌是被动作，打牌是主动打出。</summary>
        OnDraw,

        /// <summary>触发：当卡牌被弃置（从手牌进入墓地/弃牌堆）时广播。对应 GameEvent.OnDiscard。
        /// 覆盖卡文："手牌触发""当你弃牌时"（全卡"手牌触发" ~5 对样例）。典型如弃牌时触发效果、弃牌视为某种代价结算。
        /// 【待接】触点：手牌弃牌结算处（HandManager/EffectEngine.Instance.Discard）调用 GameEventBus.Emit(OnDiscard, ctx)。
        /// 区别于 OnCardDied（场上死亡）：此处特指手牌区弃置。</summary>
        OnDiscard,

        /// <summary>触发：当指示物（Token/Marker）被放置到某卡/区域时广播。对应 GameEvent.OnMarkerPlaced。
        /// 覆盖卡文："当指示物被放置""放置触发"（全卡"指示物" ~61 处、"放置" ~286 处）。典型如每放置 1 指示物触发结算。
        /// 【待接】触点：指示物系统放置入口（E4-#1 放置原语）调用 GameEventBus.Emit(OnMarkerPlaced, ctx)。
        /// 需注意：高频放置场景必须配合 D-1 熔断/自指循环复核，避免"放置触发→再放置"死循环。</summary>
        OnMarkerPlaced,

        /// <summary>触发：当一张卡被封印（Seal）时广播。对应 GameEvent.OnSealed。
        /// 覆盖卡文："当卡牌被封印""封印触发"（全卡"封印" ~149 处，极高）。典型如被封印时触发、封印作为条件。
        /// 【已接线·P2】触点：封印唯一出口 `TurnManager.SealCard`（经 `ActionVerb.Seal` 与检索去向`封印`调用）。
        /// 上下文：ContextCard=被封印的卡，TriggeringPlayerId=封印者，ExtraString=宿主卡 UID（空=封印于地区）。
        /// 与 OnCardLeft 部分重叠（封印常导致卡离场回手），但语义独立：封印是状态，离场是位置变化。</summary>
        OnSealed,

        /// <summary>触发：当一张卡在场上移动（区域/位置变更）时广播。对应 GameEvent.OnMove。
        /// 覆盖卡文："当一个敌方角色或暗藏者移动时""移动触发"（全卡"移动" ~45 处）。典型如移动时触发结算。
        /// 【待接】触点：移动系统（机动/位置变更原语）完成后调用 GameEventBus.Emit(OnMove, ctx)。</summary>
        OnMove,

        /// <summary>反应触发：当一张卡/效果被"终止"（Counter/反制）时广播。对应 GameEvent.OnCounter。
        /// 覆盖卡文："终止之""当此卡被终止时"（快速行动终止堆叠目标高频）。典型如被终止时触发反击、终止响应。
        /// 【待接】触点：终止/反制动作原语（E6-TODO：Counter 等）结算处调用 GameEventBus.Emit(OnCounter, ctx)。
        /// 关联 T9（反应箭头）与 D-2（取消/替代能力）：终止是反应链核心节点。</summary>
        OnCounter,

        /// <summary>触发：当一张卡离开战场/区域（回手、封印移除、被移出游戏等非死亡离场）时广播。对应 GameEvent.OnCardLeft。
        /// 覆盖卡文："当离开战场时""离场触发"（全卡"离场" ~17 处，独立"离场触发"仅 1 处）。典型如离场时触发结算。
        /// 【待接】触点：离场判定处（区别于 OnCardDied 的死亡进墓地）调用 GameEventBus.Emit(OnCardLeft, ctx)。
        /// 与 OnCardDied 区分：死亡=进墓地；离场=任意原因离开战场（含死亡，但此处仅指"非死亡离场"以保持互斥清晰）。</summary>
        OnCardLeft,

        /// <summary>触发：战斗对抗（Strength 类型）获胜时广播。对应 GameEvent.OnCombatWon。
        /// 触发语义：CombatManager.ResolveWinner 结算战斗对抗分出胜者后，经 TriggerEmitPoints.OnCombatWon 广播；
        /// 由威名类效果（JC018 等）响应，条件 WinnerIsSelf 判定"本卡控制者是否为对抗获胜方"。
        /// 放置逻辑参考 JC035 的 PlaceToken 势力标记落点（ZoneDetailId）。
        /// 【后续拓展·B 预留】调查对抗获胜 → OnInvestigationWon；势力对抗(Power)获胜 → OnPowerWon；
        /// 二者复用同一 WinnerIsSelf 条件与 StackEffectInstance.WinnerId 透传链路，仅需新增枚举 + EventToTiming 映射 + TriggerEmitPoints.Emit 方法。</summary>
        OnCombatWon,

        /// <summary>秘社激活能力（C组衍生）。对应玩家双击秘社 UI 弹出激活窗口、选择某激活选项后发动。
        /// 与 CharacterActivated/AttachmentActivated 并列，但来源是 CouncilZone 中的秘社实例；非快速行动、需门槛判定、进堆叠。
        /// 触点：CouncilCardUI 双击 → PlayerActionService 激活入口（门槛判定 + 进堆叠 + TargetRules 选目标）。
        /// 注意：秘社卡可含多个激活选项（ActivationOptions），每个选项视为一条独立的 CouncilActivated 效果流。</summary>
        CouncilActivated,

        /// <summary>【P3】触发：**一次势力对抗结束时**广播（含平局、含无人获得标记的情况）。对应 GameEvent.OnPowerCombatEnded。
        /// 与 `OnCombatWon` 的区别：后者只在"分出胜者的战斗对抗"后发；本时机在势力对抗结束时无条件发。
        /// 供【声望】（`KeywordEffects.Renown()`）响应：条件谓词 `RenownMajorityInSameArea` 比较该地区双方"声望角色"数量，
        /// 由较多的一方在该地区放置一个势力标志（多个声望角色也只放 1 枚，广播窗口去重）。</summary>
        OnPowerCombatEnded,

        /// <summary>【P3】触发：**调查对抗（Investigation）获胜**时广播。对应 `GameEvent.OnInvestigationWon`。
        /// 与 `OnCombatWon` 并列（后者只覆盖战斗对抗 Strength）；**平局/0:0 不广播**（无胜者语义）。
        /// 供 JC072「当你赢得**其所参与**的调查对抗时…」类效果响应：条件
        /// `WinnerIsSelfInSameAreaWithSelfParticipating`（本卡在争夺区、属获胜方、且**未横置**
        /// ——横置的角色不提供能力值，不算参与）。</summary>
        OnInvestigationWon,

        /// <summary>【P3】触发：**本卡翻面为暗藏者**（"被潜伏"）时广播。对应 `GameEvent.OnLatent`。
        /// 触点：装配层订阅 `CardManager.OnCardStateChanged` 的 `CovertChanged`，仅在 `IsCovert == true` 时 Emit
        /// （暗藏→正面由既有的 `UncoverTrigger` 负责，两者互不重叠）。
        /// 语义：**自身**时机——只有被潜伏的那张卡自己的 `OnLatent` 效果会被收集（与进场/现身同款）。
        /// 覆盖 JC054「潜伏强制触发：对所有位于本地区的其他角色造成 1 点伤害」（群体伤害＝`MassMode.AllInArea`）。</summary>
        OnLatent,

        /// <summary>【JC034·2026-10-30 用户口径】**持续能力的"直接结算"时机**——**不入堆叠、不进触发排序窗**。
        ///
        /// 适用形态：卡文前缀写「**持续**：当…时…你可以…」，而动作必须由玩家**当场**决定、
        /// 且**必须阻塞后续流程**的效果（JC034「持续：当你赢得一次战斗对抗时…你可以令目标对手弃一张手牌」）。
        /// 用户原文：「不需要经过触发流程…窗口是在战斗对抗伤害分配后立刻打开的，会阻塞进程，
        /// 选择是否弃牌并且结算完弃牌后才会继续后续进程」。
        ///
        /// 与相邻概念的分工（三者别混）：
        ///  · `Continuous`      = 常驻**授予/规则**（图标、属性、静止规则、费用修正），时机语义只有"在不在场"；
        ///  · `OnCombatWon` 等  = **触发**：收集 → 触发排序窗 → 入堆叠 → 双方让过 → 结算（可被响应）；
        ///  · 本值              = **持续能力 + 事件时机**：消费点在事件发生处**直接**调
        ///                        `EffectEngine.RunContinuousDirectAsync`（问"是否发动" → 当场取目标 → await 结算完成），
        ///                        全过程**同步阻塞**调用方，不产生任何堆叠条目、不开放优先权窗口。
        ///
        /// 绑定哪个事件：见 `EffectData.DirectKind`（当前只有 `CombatWon`，触点＝`CombatManager`
        /// 在战斗对抗**伤害分配完成之后**、广播 `OnCombatWon` **之前**）。
        /// 生命周期：与其它持续能力一致——卡在生效区（`IsEffectActiveInZone`）、正面朝上、文本未被屏蔽即可用，
        /// 每次事件都可用（不是一次性）。
        /// </summary>
        ContinuousDirect,

        /// <summary>
        /// 【隐秘对抗·用户 2026-10-31】触发：**一次隐秘对抗分出胜者**后广播（平手/跳过 ⇒ 不广播）。
        /// 对应 `GameEvent.OnSecretDuelWon`；触点＝`EffectEngine` 的 `SecretDuel` 动词（奖励落地后、展示牌回底前）。
        /// `ctx.TriggeringPlayerId`＝**获胜方玩家**；`SourceCard=null`（由收集阶段按"在场卡"各自注入 source）。
        /// 供卡文"若你赢得本次隐秘对抗…"响应（条件谓词 `SecretDuelWinnerIsSelf`）。
        /// 与 `OnSecretDuelEnded` 的分工：本时机**只在有人获胜**时发；"结束后"类效果用后者。
        /// </summary>
        OnSecretDuelWon,

        /// <summary>
        /// 【隐秘对抗·用户 2026-10-31】触发：**一次隐秘对抗结束**（奖励处理完毕、展示牌回底之前）广播，
        /// **含平手**（`ctx.TriggeringPlayerId = -1`）。
        /// 对应 `GameEvent.OnSecretDuelEnded`。
        /// 供卡文"在本次隐秘对抗后…"（不要求获胜，如"隐秘：+2，在本次隐秘对抗后，若你的资产区具有【黄】…"）响应。
        /// ⚠ "双方中有一方无手牌 ⇒ 本次隐秘对抗**不发生**"属**未发生**，两个事件都**不**广播。
        /// </summary>
        OnSecretDuelEnded,

        /// <summary>
        /// 【XQ 批次·2026-10-31】**旁观进场触发**：当**另一张**卡进场时，本卡（旁观者）触发。
        ///
        /// 为什么必须与 `EnterTrigger` 分开：`EnterTrigger` 是**自身语义**——`TriggerRegistry` 的
        /// 规则 1.6 只收集"触发源卡 == 事件来源卡"的那些效果（否则任何卡进场都会误触发别人身上
        /// 的进场效果，JC002 实测过）。卡文写「当**另一个**本方法师角色进场时」/「每当一个本方声望角色
        /// 进场时」是**旁观**语义，用 `EnterTrigger` 会**永远收不到**（那条注释当时就写明：将来出现旁观效果
        /// "需另加时机或谓词，不在此放开"）。本值即那个"另加的时机"。
        ///
        /// 取值方式：共用同一个总线事件 `GameEvent.EnterTrigger`（触点不变、不新增 Emit），
        /// 由 `TriggerRegistry` 在"每个事件可接受的时机集合"里额外放行本值。
        /// **事件上下文**：`ctx.SourceCard`＝**进场的那张卡**；判定"是不是本方/什么类别/是不是另一个"
        /// 一律写成条件谓词（见 `EnteredAllySubCategory`），**不要**在收集层硬编码。
        ///
        /// 全库待用 10 张（XQ005 天火的捷列娃、XQ026 通缉令、"每当另一个本方邪教徒进场时…"等）。
        /// </summary>
        EnterTriggerOther,

        /// <summary>
        /// 【赢取地区触发·2026-11·改】**地区卡自身的赢取触发能力**（赢取流程第5步）：与 `OnAreaWon`（第1步广播、
        /// 收集玩家卡"当你赢取本地区时…"触发）是**两个不同时点**，切勿混用。
        /// 触发主体＝**被赢走的地区卡本身**（不是玩家卡）。
        /// 结算入口＝**标准触发管线** `TurnManager.RunTriggerPhase`（与所有触发效果同通道，不搞独立引擎）：
        ///   · `TurnManager.ResolveEntry` 在 `AreaWon` 结算后，把本地区 `EffectDataList` 中
        ///     `Timing==AreaWinTrigger` 的效果收集为 `StackEffectInstance` 触发并交 `RunTriggerPhase`；
        ///   · **不做额外"是否发动"确认弹窗**：玩家在触发排序/选序弹窗中"把效果加入堆叠"即＝选择发动，
        ///     "拒绝加入堆叠"（联机网关 Cancel）即＝不发动——与其他触发效果口径完全一致；
        ///   · `Forced=true` 的赢取触发为强制（联机网关 `ForceChoice=true`，不可放弃），`Forced=false` 为可选；
        ///   · 入栈后由 `EffectEngine.ResolveEffect` 直接结算（不二次询问"是否发动"）。
        /// </summary>
        AreaWinTrigger,

        /// <summary>
        /// 【地区行动能力·2026-11】**地区卡自身的"行动"激活能力**（玩家**双击地区**发动）。
        ///
        /// 与 `AreaWinTrigger` 的区别：后者是"被赢走时"自动触发；本时机是**玩家主动发动**，进堆叠、
        /// 有费用/代价、受行动权与"每回合次数"限制（卡文形如「行动1，横置一个位于本地区的角色：…」）。
        ///
        /// 三条硬约束（用户 2026-11 口径，实现时必须一起满足）：
        ///  ① **双方玩家都能发动**同一张地区卡的能力（地区实例只有一份、归属赢取者，但能力不是赢取者专属）；
        ///  ② **使用次数双方各自独立计数**：A 用过之后 B 仍可发动一次（计数键＝`地区UID#EffectId#玩家号`，
        ///     不复用 `CardInstance` 的每卡计数——那是**单实例**维度，共享实例会把两人并成一桶）；
        ///  ③ 「横置一个位于本地区的角色」作为代价时，**只能横置发动者自己操控的角色**
        ///     （不是地区控制者/赢取者的角色）。
        ///
        /// 入口＝`EffectEngine.ActivateAreaAbility`（唯一权威门禁 + 代价 + 入堆叠）与
        /// `EffectEngine.GetAreaActivatableEffect`（候选/可用查询，同一份判定）。**不进** `ActivateAbility`
        /// 的 Timing 白名单——那条路径处处假设"来源卡是玩家卡/秘社卡且在某个 Zone 里"，
        /// 地区卡恰好一条都不满足（地区实例由 `AreaManager` 自持、不在任何 Zone）。
        /// </summary>
        AreaActivated,

        /// <summary>
        /// 【LC 批B5·2026-11-08】**受到伤害时触发**（自身语义：只有受伤那张卡自己的效果成立）。
        /// 事件＝`GameEvent.OnDamaged`，触点＝`CardManager.DealDamageToInstance` 写完伤害立刻广播；
        /// `TriggerContext.ExtraInt`＝本次伤害点数，配 `ValueExpr="事件数量"` 可读到"等量"。
        /// 缺省无卡声明 ⇒ 老路径逐字不变；整批分配由 `BeginTriggerBatch` 合并开窗（原子锁内不开窗）。
        /// </summary>
        OnDamaged,

        /// <summary>
        /// 【LC 批B5·2026-11-08】**受到创伤时触发**（自身语义）。事件＝`GameEvent.OnTrauma`。
        /// 与 `OnDamaged` 互斥：创伤不是伤害（规则书 §13.1），两者互不广播。
        /// </summary>
        OnTrauma,

        /// <summary>
        /// 【转生·2026-11-09 用户口径】**以任意形式进入墓地时触发**（自身语义）。
        ///
        /// 事件＝`GameEvent.OnEnterGraveyard`，触点＝`ZoneManager.MoveToGraveyard` ——
        /// 那是**进墓地的唯一出口**（消灭/牺牲/弃置/效果搬运/从牌库磨牌全经此），
        /// 所以用户说的"以任意形式"天然成立，不需要逐个动作打补丁。
        ///
        /// 与既有两个时机的分工（**别混用**）：
        ///  · `OnDiscard` 只覆盖**手牌弃置**（从手牌进墓地）；
        ///  · `OnCardDied` 只覆盖**场上角色死亡**；
        ///  · 本时机覆盖**所有来源**（牌库/手牌/场上/堆叠），含非角色卡。
        /// </summary>
        OnEnterGraveyard,

        /// <summary>
        /// 【JZ 批 I·2026-11-11 用户裁定"可以增加广播"】**以任意形式离开墓地时触发**。
        ///
        /// 事件＝`GameEvent.OnLeaveGraveyard`，触点＝`ZoneManager.RemoveFromAllZones` ——
        /// 那是**所有区域移动的唯一出口**（`MoveToArea` / `MoveToHand` / `MoveToDeck*` / `MoveToAsset` /
        /// `MoveToAttachedZone` / 再次进墓地 全部经此），所以在这里判"原区==墓地且新区!=墓地"
        /// 就等于"离开墓地"，不必逐个入口打补丁（与 `OnEnterGraveyard` 同一思路）。
        ///
        /// 与相邻时机的分工（**别混用**）：
        ///  · `OnEnterGraveyard`＝**进**墓地（磨牌/弃置/消灭都算）；
        ///  · `OnCardLeft`＝**离开场上**（争夺区/附属区 → 别处），与墓地区无关；
        ///  · 本时机＝**墓地 → 任何其它区域**（回手/返场/回牌库）。三者互不覆盖。
        ///
        /// 卡文出处：JZ053-2「触发：每当一张**角色牌离开你的墓地**时，在目标地区生成一个行尸指示物角色」。
        /// 收集侧筛"角色牌"用 `EventCardFilter`（`类别:角色`）、筛"你的"用 `EventCardRelation="本方"`
        /// （**收集层**门禁，不写 `Condition`——写成条件会在结算时按选定目标重判，被 `ElseBranch` 吞掉）。
        /// </summary>
        OnLeaveGraveyard,

        /// <summary>
        /// 【状态触发·2026-11-10】「**条件达成即触发**」——**不是事件型**，没有对应的 `GameEvent`，
        /// 也不进 `TriggerRegistry.EventToTiming` 映射。
        ///
        /// 语义（用户口径，落地于 `Script/Manager/StateTriggerRule.cs`）：
        ///  · 条件写在 `Condition.Predicate` + `Condition.Param`（沿用条件谓词体系，不做第二套）；
        ///  · 由 `TurnManager` 在**局面收尾**（堆叠已空且原子锁已解）调用 `TriggerRegistry.EvaluateStateTriggers`
        ///    重算，条件为真且**本卡这条效果从未触发过**时入堆叠一次；
        ///  · 触发即写"已触发"标记（`CardInstance` 上按 `EffectId` 记账，跨回合**不**重置）⇒ 不会无限循环，
        ///    也不会因条件反复为真而重复入堆。
        ///
        /// 为什么不用事件：卡文写的是「**当你操控四个或更多仙灵角色时**，转变」这类**状态**，
        /// 没有任何"发生了某事"的时刻可挂（`OnCardDied` / `OnMove` 都只是状态变化的**一部分**来源）。
        ///
        /// ⚠ 允许的谓词白名单在 `StateTriggerRule.AllowedPredicates`；**未登记 ⇒ 不触发**（fail-closed）。
        /// 理由：`EffectEngine.EvaluateCondition` 的 `default` 分支是**恒真**（为了让老卡不因笔误卡死），
        /// 直接拿来做状态触发会让"谓词名写错"变成"永远达成"。
        /// </summary>
        StateCondition,

        /// <summary>
        /// 【JZ 批 E·2026-11-11】**旁观现身触发**：当**另一张**卡从暗藏者现身时，本卡（旁观者）触发。
        ///
        /// 与 `EnterTriggerOther` 完全同构，只是把"进场"换成"现身"：
        /// `UncoverTrigger` 是**自身语义**——`TriggerRegistry` 的规则 1.6 只收集"触发源卡 == 事件来源卡"
        /// 的那些效果（该门禁当初是为了堵"n 张同名卡被重复触发 n(n+1)/2 次"，见 `TriggerRegistry` 内注释），
        /// 卡文写「当**一个本方吸血鬼角色现身**时」的旁观者用 `UncoverTrigger` 会**永远收不到**。
        ///
        /// 取值方式：**共用同一个总线事件** `GameEvent.UncoverTrigger`（触点不变、**不新增 Emit**——
        /// `CardManager.RevealCard` / `TurnManager` 的现身广播本来就带着 `ctx.SourceCard`＝现身的那张卡，
        /// 任何卡都收得到，缺的只是收集侧放行），由 `TriggerRegistry` 在"每个事件可接受的时机集合"里额外放行本值。
        /// **事件上下文**：`ctx.SourceCard` ＝**现身的那张卡**；"是不是本方 / 什么类别 / 是不是另一个 / 同不同地区"
        /// 一律写成收集层的**事件卡门禁**（`EventCardFilter` ＋ `EventCardRelation` ＋ `EventCardExcludeSelf`
        /// ＋ `EventCardSameAreaAsSelf`），**不要**在收集层硬编码。
        ///
        /// 首用：JZ029 锐齿颈环「触发：当一个本方吸血鬼角色现身时，你可以将锐齿颈环移回其拥有者手中」。
        /// </summary>
        UncoverTriggerOther,
        /// <summary>旁观封印，复用 OnSealed 广播。</summary>
        OnSealedOther,
        /// <summary>任意卡实际由未横置变为横置。</summary>
        OnTapped,
        /// <summary>实际检视一张卡；不包括公开展示。</summary>
        OnInspected,
        /// <summary>被消灭（不包括牺牲或致死伤害），死亡之前收集。</summary>
        OnDestroyed,
        /// <summary>
        /// 【2026-11-28·NP65】**一张卡被某张牌指定为目标**时（触点＝`TurnManager.PlayCard` 入栈后，
        /// 逐卡目标各广播一次 ⇒ 同一张牌对同一目标天然只算一次）。
        ///
        /// 与 `OnCardPlayed` 的分工（**别混**）：那个是"有牌被打出"（与目标无关，任何一次打出都广播）；
        /// 本时机是"**这张卡**被选为目标"，一次多目标打出会对每个目标各广播一次。
        ///
        /// 事件上下文（收集侧据此判，**不要**写成 `Condition`——事件是既成事实，结算时重判会被
        /// `ElseBranch` 吞掉）：
        ///  · `ctx.SourceCard` / `ctx.ContextCard` ＝ **被指定的卡**（事件主体）；
        ///  · `ctx.CauseCard` ＝ **指定它的那张牌**（→ `EventCardFilter` / `EventCardRelation` 的判定对象）；
        ///  · `ctx.TriggeringPlayerId` ＝ 打出者；`ctx.TargetAreaId` ＝ 事件主体当时所在地区。
        ///
        /// 收集侧门禁：
        ///  · **事件主体**（"本方罪犯"这类）用本轮新增的 `EventSubjectFilter` / `EventSubjectRelation`；
        ///  · **事件卡**（"敌方事务牌"这类）沿用 `EventCardFilter` / `EventCardRelation`；
        ///  · 附属要收"受此结附的角色成为目标"用 `EventCardIsAttachHost`（事件主体＝宿主）。
        ///
        /// **不**在 `selfOnlyTiming` 里：这是**旁观型**时机（CQ007 任何本方吸血鬼/法师成为目标都触发），
        /// 加进去会让旁观效果永远收不到。
        ///
        /// 首用：CQ007-2「当一个本方吸血鬼或法师角色成为敌方事务牌的目标时，抓一张牌」、
        /// CQ022-2「每当受此结附的角色成为事务牌的目标时，你抓一张牌」。
        /// WM058-1（"支付 1 否则终止"）另需**征收窗**，只做本时机还不够，见回执 §十二。
        /// </summary>
        OnBecomeTarget,
        /// <summary>本回合首次隐秘对抗结束，事件卡是指定座位刚回牌库的展示牌。</summary>
        OnFirstSecretDuelEnded,
        /// <summary>
        /// 【CQ-F02·NP09】同一次牌库入墓动作的批次触发（"每当有一张或更多角色牌从本方牌库置入墓地时"）。
        /// 对应 `GameEvent.OnDeckCardsEnteredGraveyard`；按批次只收集一次，逐张 `OnEnterGraveyard` 保持原语义。
        /// </summary>
        OnDeckCardsEnteredGraveyard,
        /// <summary>
        /// 【BH 批2·BH008】旁观移动触发：当另一张卡在场上跨地区移动时，本卡（旁观者）触发。
        /// 与 `EnterTriggerOther`/`UncoverTriggerOther`/`OnSealedOther` 同构，共用 `GameEvent.OnMove` 广播；
        /// 配合 `OnMoveFromAreaOnly = true` 仅匹配地区间移动（排除进场），阵营与类别通过事件卡门禁筛选。
        /// </summary>
        OnMoveOther,
        /// <summary>
        /// 【BQ 批4A·BQ030】旁观结附触发：当一个附属完成结附落地（`ZoneManager.AttachAndRegister`）时触发。
        /// 对应 `GameEvent.OnAttached`；不在 `selfOnlyTiming` 内，配合 `AttachHostKind` / `AttachHostRelation`
        /// 筛选宿主类型与阵营（如 BQ030「当一个附属结附于本方角色上时」）。
        /// </summary>
        OnAttached,
        /// <summary>只由写明【核心】的其他效果发动。</summary>
        CoreAbility,
        /// <summary>任务地区已由赢家取得并完成赢取结算。</summary>
        OnTaskAreaWon,
        OnCoreAbilityInvoked,
        OnStrikeStacked,
    }

    /// <summary>
    /// 【JC034·2026-10-30】`EffectTiming.ContinuousDirect` 的**事件时机**（"持续：当…"里的"当…"）。
    /// 与 `GameEvent` 分离的原因：那边是"总线事件的枚举"，本枚举只声明"哪几个事件点已经接入了
    /// 『持续能力直接结算』的消费点"，未接入的事件不应被卡数据误用（误用=永远不触发）。
    /// </summary>
    public enum ContinuousDirectKind
    {
        /// <summary>未声明（不会被任何消费点收集）。</summary>
        None = 0,
        /// <summary>**战斗对抗伤害分配完成之后**（触点＝`CombatManager`：伤害已落地、获胜触发尚未广播）。
        /// 语义＝"当你赢得一次战斗对抗时"；`Condition` 里的 `WinnerIsSelf*` 谓词照常可用。</summary>
        CombatWon = 1,

        /// <summary>
        /// 【WM014-2·2026-12-01】战斗对抗**判定胜者之后、分配伤害之前**（触点＝`CombatManager.ResolveStrengthDamageAsync`）。
        ///
        /// 语义＝**替代式**："你可以不造成战斗伤害，改为……"。与 `CombatWon` 的区别＝时点与效果方向：
        ///  · `CombatWon` 在伤害已落地之后跑附加收益（JC034 弃牌）；
        ///  · 本项在伤害**尚未分配**时询问，玩家答"是" ⇒ 调用方**整段跳过伤害分配窗口**
        ///    （`RunCombatDamageReplacementAsync` 返回 true）。
        ///
        /// 消费点唯一：`EffectEngine.RunCombatDamageReplacementAsync`（收集 → 问 → 选目标 → `ResolveEffectAsync`）。
        /// 三条硬约束：
        ///  ① **必须**至少有一个合法替代目标才询问（没有目标就不问，照常分配伤害，绝不白送）；
        ///  ② `Forced` 一律 false（卡文是「你可以」），未回答/无网关 ⇒ 不替代（fail-closed，伤害照常）；
        ///  ③ 本次战斗**没有**合法承伤目标时也**不**询问：无处可落的伤害没有"不造成"可言，
        ///     否则等价于"凭空白杀一个暗藏者"。
        /// </summary>
        CombatWonBeforeDamage = 2,

        /// <summary>
        /// 【BH 批4·BH012 夜班员工（BH-R02 裁定）】**势力对抗结算获胜之后**（触点＝`CombatManager`：
        /// 势力标志已落地、不入堆叠、不进触发排序窗、不可被响应）。
        /// 语义＝"当你赢得…所参与的势力对抗时"（引擎级无堆叠直结）。
        /// </summary>
        PowerCombatWon = 3,
        SecretDuelWon,
        CoreAbilityInvoked,
    }

    /// <summary>打出时机（仅事务卡/快速行动用，描述"何时允许打出"）。</summary>
    public enum PlayTiming
    {
        MainPhase,     // 主阶段/专属步骤打出
        Response,      // 堆叠开放时作为响应插队打出（快速行动默认）
        NonResponsive, // 卡文注明"不能以响应打出"
    }

    /// <summary>效果生效位置（ZoneScope，声明式生效区）。
    /// 方案C（声明式 Scope）默认推导见 EffectEngine.Instance.GetDefaultScope/IsEffectActiveInZone。
    /// 每个 EffectData 可声明其生效区；Specified=未声明，回退到卡类型默认区。
    /// 未来扩展（如"墓地/卡组生效"）在此枚举补值并在 GetDefaultScope/IsEffectActiveInZone 加分支即可。</summary>
    public enum ZoneScope
    {
        AreaZone,      // 争夺区（角色默认生效位置）
        HandZone,      // 手牌区（如"公开"关键字仅约束手牌派遣暗藏）
        AttachTarget,  // 结附于合法目标时（附属默认；严格规则下=仅 AttachedZone）
        AssetZone,     // 资产区
        Graveyard,     // 墓地（未来扩展：墓地生效效果）
        DeckZone,      // 卡组（未来扩展：卡组生效效果）
        SealedZone,    // 【P3·K16 触发版】封印区：`TurnManager.SealCard` 先把被封印卡移入封印区再广播 OnSealed，
                       // 故"被封印在一个角色上时…"类自身触发的**触发时来源区＝封印区**（JC110/JC100）。
        CouncilZone,   // 【P0·修复】秘社区的**秘社卡默认生效区**：`CouncilCardData` 的实例 `PlayerTemplate == null`
                       // （模板类型是 `CouncilCardData` 而非 `PlayerCardData`），`GetDefaultScope` 原先落到
                       // `Specified` → `ScopeMatchesZone` 的 `default: false` ⇒ **秘社激活被权威门禁无条件拒绝**
                       // （`EffectEngine.ActivateAbility` 的生效区校验），表现为"秘社能点、点完没反应"。
                       // 现在：秘社卡默认生效区＝本值，`ScopeMatchesZone` 命中 `CardZone.CouncilZone`。
        Specified,     // 由卡文指定区域（未声明→回退卡类型默认）
        /// <summary>
        /// 【WM 批P·2026-11-19】**手牌或争夺区**都生效（「打出**或**付费现身」共用一条声明，WM024
        /// 「敌方秘社上每有一个【暴露】，打出或付费现身阿剌穆特杀手的费用就减少2」）。
        ///
        /// 为什么不能拆两条：卡在**手牌**时是"打出"通道、在**争夺区（暗藏）**时是"付费现身"通道，
        /// 两者由所在区天然互斥；但 `Scope` 是单值 ⇒ 拆成 `HandZone` + `AreaZone` 两条声明虽然"同一时刻只有一条命中"，
        /// 却会在 `DynamicCostModification` 的逐条累加里留下"两条都算"的自证陷阱（今后谁放宽 `IsEffectActiveInZone`
        /// 就会静默双减）。本值把语义写进一处。
        /// 不写成"任意区"：卡被弃进墓地后不该再减费。
        /// </summary>
        HandOrArea,
        AreaOrSealedOnCharacter,
        ScoreZone,
    }

    /// <summary>静止/禁止效果种类（D19-⑤ 打通：让"不能被装备结附"等静止效果可被系统识别与校验）。
    /// 与持续关键字授予（公开）不同——静止效果是规则约束，常驻、不授出能力，挂在 CardInstance.StaticFlags。
    /// 采用通用枚举而非单布尔，以便未来"不能被锁定/不能成为目标/不能被横置"等零成本扩展。</summary>
    public enum StaticKind
    {
        CannotBeAttached,   // 不能被装备/附属结附（如 JC001 通灵猫头鹰）
        BlockDeployCovert,  // 全局封锁：当本卡未横置时，控制者的对手不能进行秘密派遣行动（JC068 阿格斯IV）
        /// <summary>
        /// 【P3·K18】来源卡**所在地区略过指定对抗步骤**（JC098「持续：本地区略过调查对抗步骤」）。
        /// `StaticEffect.Param` ＝对抗名，可 `,` 组合：`"调查"` / `"战斗"` / `"势力"`（缺省空＝"调查"）。
        /// 生命周期：挂 `EffectTiming.Continuous` 的同一 `EffectData` 上 → 前提满足时由 `RegisterPersistent` 登记，
        /// 离场/前提丧失时注销；消费点＝`TurnManager.NextCombatStepOfArea`（阶段推进时选"第一个未被跳过的对抗步骤"）
        /// 经 `EffectEngine.AreaSkipsCombat` 实时判定（按卡**当前**所在争夺区匹配地区，故移动换区自动跟随）。
        /// 语义＝**该步骤在流程里直接不存在**（不进入该阶段、不给该步骤的优先权窗口），
        /// 与"进入了但不结算对抗"不同（用户 2026-10 口径）。
        /// </summary>
        SkipAreaCombat,
        /// <summary>
        /// 【P3·K21】来源卡**所在地区内的"敌方"暗藏者不能参与势力对抗**（JC023 范·弥尔顿
        /// 「持续：所有本地区的敌方暗藏者不能参与势力对抗」）。
        /// 语义："敌方"＝**非本卡控制者**（不对称：只抹掉对手的暗藏者势力贡献，本方暗藏者照常贡献）。
        /// 生命周期与 `SkipAreaCombat` 同款（`Timing = Continuous` 同一 `EffectData`，前提满足登记 / 离场注销）；
        /// 消费点＝`AreaStatsCalculator`（对抗结算与 UI 展示共用的单一真相源），
        /// 判定按卡**当前**所在地实时匹配地区（`EffectEngine.ExcludesCovertPower`）。
        /// </summary>
        ExcludeCovertPower,
        /// <summary>
        /// 【P3·K29/K21】来源卡**在场期间**，**敌方**（＝非本卡控制者）**其上有牌封印的角色**在重置步骤中
        /// **不能被重置**（JC108 乔治·帕佐，织梦人「持续：只要…在场，所有其上有牌封印的敌方角色于重置步骤中不能被重置」）。
        /// 生命周期与 `SkipAreaCombat`/`ExcludeCovertPower` 同款（`Timing = Continuous` 同一 `EffectData`，
        /// 前提满足登记 / 离场、前提丧失、卡失效时注销）；**不按地区匹配**（卡文无"本地区"限定 → 全局）。
        /// 消费点＝`CardManager.UntapAll`（重置步骤的唯一解横置出口），判定
        /// `EffectEngine.IsUntapBlocked(card)`。
        /// </summary>
        NoUntapWithSealedCards,
        /// <summary>
        /// 【P3·K18】来源卡**所在地区**在对抗阶段中**额外进行一次势力对抗**（JC067 约翰·F·纳特里
        /// 「持续：本地区在对抗阶段时额外进行一次势力对抗」）。
        /// 生命周期与 `SkipAreaCombat` 同款（`Timing = Continuous` 同一 `EffectData`，前提满足登记 / 离场注销；
        /// 按卡**当前**所在争夺区实时匹配地区）；消费点＝`TurnManager.AdvancePhase` 的 `CombatPower` 分支：
        /// 当前地区本回合还没跑过追加的那次 → 原地再进一次 `CombatPower`（同地区同类型），跑完再推进地区游标。
        /// **每地区每回合至多追加一次**（`TurnManager` 用"本回合已追加地区集合"去重，重置步骤清空）。
        /// </summary>
        ExtraAreaPowerContest,
        /// <summary>
        /// 【地区卡·批次3·2026-11-02】**本地区**的【声望】能力**额外触发一次**
        /// （DQ016 洛杉矶「持续：该地区上所有角色的声望能力额外触发一次」）。
        ///
        /// 语义与消费点（用户 2026-11-02 口径："声望的多次触发上，所有声望效果加入堆叠时
        /// **将两条声望效果加入堆叠**"；"声望单地区只能添加一个标记的规定，在这个地区内**改成可以添加两个标记**"）：
        ///  · `TriggerRegistry.HandleEvent` 在 `OnPowerCombatEnded` 收集完成后，把每条声望触发
        ///    （条件谓词 `RenownMajorityInSameArea`）**再复制一条**并入同一批 ⇒ 排序窗里是两条声望效果，
        ///    玩家可分别放弃/入堆叠；
        ///  · 放置去重窗口的上限由 1 提升到 2（`EffectEngine.GetPlacementDedupCap`）⇒ 两条都落地时
        ///    该地区本次广播最多 +2 枚势力标志（不再是"同一次广播只 +1"）。
        ///
        /// 声明方：地区卡模板的 `Timing = Continuous/Static` 效果（DQ016 是**地区卡**）。
        /// 判定入口＝`EffectEngine.AreaHasRenownDouble(areaUid)`——地区卡实例不在任何 Zone 里，
        /// 故本标记不做 `CardInstance.StaticFlags` 登记，改为**实时读地区实例模板**（见该方法注释）。
        /// </summary>
        AreaRenownDouble,
        /// <summary>
        /// 【P3·K21】来源卡**在场期间**，场上**带"锁定标记/锁定标志"的卡不能【翻面】**
        /// （JC122 哈克·亚当斯「持续：只要哈克·亚当斯在场，所有具有锁定标记的角色或暗藏者不能翻面」）。
        /// **2026-10-30 用户实测补齐（`B-JC122-1`）**：卡文写的是"不能**翻面**"，**两个方向都封**——
        ///  ① 暗藏者 → 正面（**现身**）：玩家入口 `TurnManager.RevealCovert`、效果入口 `ActionVerb.Uncover`；
        ///  ② 正面角色 → 暗藏者（**潜伏**）：效果入口 `ActionVerb.Latent`（如 JC063 选项一）。
        /// 早先只封 ①（2026-09 口径），实测"带锁定标记的角色仍能被效果翻面"⇒ 现补齐 ②。
        /// `Param` ＝标志名，可 `,` 组合（缺省＝`"锁定标记,锁定标志"`，卡库两种写法并存）。
        /// 生命周期与 `NoUntapWithSealedCards` 同款（`Timing = Continuous`，前提满足登记 / 离场注销）；
        /// 消费点＝判定 `EffectEngine.IsFlipBlocked(card)`（＝`IsRevealBlocked` 的方向无关版本）。
        /// </summary>
        NoRevealWithLockCounter,
        /// <summary>
        /// 【P3·K25】来源卡在场上时，**同一控制者至多操控 1 张「道途」**（JC034 心兽之道
        /// 「你只能操控至多一个道途」）。声明方式：`Timing = Static` + 本标记（经 `RegisterPersistent`
        /// 的静止分支落到 `CardInstance.StaticFlags`）；**只声明在印了该规则的卡上**——
        /// 未印该规则的「道途」卡不受限制。
        /// 消费点＝`PathRule`（新建，与 `LeaderRule` 同款）：进场/移动后（`ZoneManager.OnPostMove`）若该控制者
        /// 场上「道途」数 &gt; 1 且其中任一携带本标记 → **立刻由该控制者选择一个牺牲**（不入堆叠、不可被响应，
        /// 牺牲＝死亡并广播死亡触发）；单机走 `（已删除的）IGameUIHooks.PromptPickCard`、联机走 `Kind.SelectTarget`、
        /// 无 UI/网关走确定性兜底（优先牺牲最新进场者）。
        /// **用户 2026-09 口径**：与【领袖】同一套处理（存在多个道途时**玩家选择一个牺牲**）。
        /// </summary>
        UniquePathAtMostOne,
        /// <summary>
        /// 【P3·K4】来源卡**未结附于角色**时**不能移动**（JC121 空鸣御守的「不能移动」前缀）。
        /// **用户 2026-09 口径（§7.4b A18/A19）**：
        ///  · 这是**独立效果行**，**只有未结附于角色时才生效**；结附于角色时本卡随角色一起移动（不适用本条）；
        ///  · "移动"**涵盖机动 / 效果移动 / 置换**（实现上收口在 `CardManager.MoveCardToArea` 唯一入口）。
        /// 声明方式：`Timing = Static` + 本标记 + `Scope = AreaZone`
        /// （未结附时本卡位于争夺区，区域化注册天然只在该状态成立——结附后进入附属区即自动注销）。
        /// 消费点＝`CardManager.MoveCardToArea`（`EffectEngine.HasStaticFlag(card, …)` 判定 + `AttachedTo == null` 复核）。
        /// </summary>
        CannotMoveWhileUnattached,
        /// <summary>
        /// 【WM096·2026-12-01】**受此结附的角色**（＝宿主）的四条禁止：
        /// 「不能移动，不能参与调查、战斗和势力对抗，其行动能力不能发动」。
        ///
        /// 与 `CannotMoveWhileUnattached`（锁**自己**）方向相反：本项由**附属**声明、锁的是**宿主**。
        /// 声明方式：`Timing = Continuous` ＋ `Scope = AttachTarget` ＋ 本标记（来源＝附属卡）。
        ///
        /// 单一判据＝`EffectEngine.IsHostLocked(host)`：扫宿主的 `AttachedCards`，任一附属
        /// （未翻面、文本未空白）的 `EffectiveEffects` 里带本标记即成立——**不经过**持续登记表，
        /// 因为判据要在"数值求和"这种高频纯函数里即时可用（同 `EternalCardRule.HasEternal` 的做法）。
        ///
        /// 四个消费点（缺一个就是"锁了一半"）：
        ///  ① `AreaStatsCalculator.GetAreaStats`/`SumPlayerValue` —— 三项对抗贡献＝0（含 UI 地区合计）；
        ///  ② `CombatManager.ParticipatedInCombat` —— 不算参战（杀伤/创伤/「参与对抗」类条件都不成立）；
        ///  ③ `CardManager.MoveCardToArea` —— 拒绝移动（机动/效果移动/置换唯一收口）；
        ///  ④ `ActivateEligibility.CheckActivateCore` —— 行动能力不可发动（候选/投影/双击同解）。
        /// 附属离场即解除（引用断开后 `AttachedCards` 里没有它）。
        /// </summary>
        LockAttachedHost,
        /// <summary>
        /// 【P3·K21·JC064 戒严】来源卡**所在/所结附的地区**：**非指定组织的角色牌不可正面打出在该地区，
        /// 也不能移动进入该地区**（卡文「所有非【国家机构】的角色牌不可正面打出在本地区，也不能移动进入本地区」）。
        /// `StaticEffect.Param` ＝组织名（本卡＝`国家机构`）。
        /// **用户 2026-09 口径（§7.4b A19）**："不能移动进入"**涵盖机动 / 效果移动 / 置换**；
        /// 卡文 FAQ 明确**允许**的两条路径不受本规则限制：① **秘密派遣**（背面进场，走 `ZoneManager.MoveToArea`）；
        /// ② **其他方式放置进场**（如"操控死尸"从墓地放进场）——实现上以"**该卡此刻是否已在场上**"区分
        /// "**移动进入**"（在场卡的位置变更 → 拦）与"**放置进场**"（从墓地/手牌/牌库进场 → 放行）。
        /// 消费点：`TurnManager.PlayCard`（正面打出到该地区）＋ `CardManager.MoveCardToArea`（移动唯一收口）
        /// 经 `EffectEngine.IsEntryBlockedByOrgRule(card, areaUid)` 判定。
        /// </summary>
        BlockNonOrgEntryInArea,
        /// <summary>
        /// 【JC081 亚洛尔·前缀】"**除装备与祝福外不受附属**"：本卡**只能被指定子类别的附属结附**。
        /// `StaticEffect.Param` ＝**子类别白名单**（`,` 分隔，本卡＝`装备,祝福`）——结附它的附属必须命中其中之一，
        /// 否则**打出阶段即拦截**（`CardManager.IsLegalPlayTarget`）、结算阶段再兜底
        /// （`TurnManager` 的结附分支）。与 `CannotBeAttached`（JC001："任何装备都不能结附"）同类实现，
        /// 只是把"一律禁止"放宽成"白名单允许"；未写白名单（Param 空）→ 放行（fail-open，防拼错静默封死）。
        /// 判定单一实现＝`EffectEngine.GetAttachSubCategoryWhitelist` / `PassesAttachWhitelist`（两端共用，不依赖引擎实例）。
        /// </summary>
        OnlyAttachWithSubCategories,
        /// <summary>
        /// 【JC057 监控员·持续】"**只要监控员未横置，你可以随时检视本地区的任一暗藏者**"：
        /// 来源卡在场上且**未横置**时，其控制者获得一条**持续可见性授权**——可以查看
        /// **与来源卡同一地区**的**暗藏者**（含对手的）的卡面。
        /// 声明方式：`Timing = Static` ＋ `Scope = AreaZone` ＋ `PrereqSpec{Kind=SelfUntapped}`
        /// （横置即失效、重置即恢复：前提由持续注册表实时重判）。
        /// 消费点＝**UI 悬浮预览的可见性判定**（`Script/Manager/CovertInspectRule.CanViewerSeeCardFace`）——
        /// 这是一条**不经过效果结算的查看通道**（"随时检视"），故判定实现为**静态纯函数**
        /// （读卡面印刷规则 + 实例态），客户端/服务端同解、不依赖 EffectEngine 实例。
        /// </summary>
        AllowInspectLocalCovert,
        /// <summary>
        /// 【LC001 西比尔·持续】「你可以**随时检视你的牌库顶牌**」：来源卡正面在争夺区期间，其控制者
        /// 获得一条**持续可见性授权**——可以查看**自己牌库顶**那张牌的卡面。
        ///
        /// 与 `AllowInspectLocalCovert`（JC057）同款：**不经过效果结算的查看通道**，判定实现为
        /// **静态纯函数** `DeckTopInspectRule`（读卡面印刷规则 ＋ 实例态），单机/客户端/服务端同解。
        ///
        /// 与 `Predict`（一次性看 X 张重排）、`Inspect`（一次性私密看某张）的区别：本授权**常驻**，
        /// 不定时、不进堆栈、不改变任何状态。牌库本身仍对双方隐藏（`SnapshotFilter` 把 Deck 全部替换为
        /// 占位），只在**服务端按座位**把"该查看者的牌库顶"作为 `GameSnapshot.DeckTopReveal` 单独下发。
        /// </summary>
        AllowInspectOwnDeckTop,
        /// <summary>
        /// 【LC015 莲月合一·持续】「**永恒**：若此卡已置入场中，不会因任何能力置入墓地
        /// （但此卡在堆叠中可被抹除现实指定）」（FAQ 原文）。
        ///
        /// 语义＝**替代式**（替换"将进墓地"这个事件为"留在原处"），不是触发式。
        /// 判定单一实现＝静态纯函数 `Script/Manager/EternalCardRule`（读卡面印刷规则 ＋ 实例态），
        /// 消费点＝`ZoneManager.MoveToGraveyard`（**进墓地的唯一收口**）——任何能力（消灭/牺牲/弃置/
        /// 效果搬运）最终都必经那里，一处拦住即全拦，不必逐个动作打补丁。
        ///
        /// 「已置入场中」＝`CurrentZone ∈ {AreaZone, AttachedZone, SealedZone}`；
        /// 卡在**堆叠**里（正在被打出）时不受保护（FAQ 明确可被「抹除现实」指定）。
        /// 声明方式：`Timing = Static` ＋ 本标记（不参与登记表，故不需要 `Continuous`）。
        /// </summary>
        Eternal,
        /// <summary>
        /// 【LC015 莲月合一·持续】「若**江莲**封印在其上，你所打出的**法术牌和阴牌**不需要支付费用，
        /// 也不需符合**忠诚需求**」。
        ///
        /// 声明方式：`Timing = Static` ＋ 本标记（`Param` 留空）。判定单一实现＝静态纯函数
        /// `Script/Manager/SorceryFreeCastRule.IsFreeCast(playerId, 模板, cm)`：
        ///  · 受益卡＝**子类别**含 `法术` 或 `阴` 的牌（两者都是子类别，不是 `CardCategory.Sorcery`）；
        ///  · 授权源＝该玩家控制、**正面**、在场（争夺区/结附区）、带本标记，且 `SealedCards` 里有
        ///    卡名**完全等于** `江莲` 的卡（与 `JC066` 的"封印牌镜像"同款读法，见 `SealedCards`）。
        /// 消费点＝`TurnManager.PlayCard`：**费用置 0**（复用 `freePlay` 通道）＋ **跳过忠诚校验**
        /// （`freePlay` 单独不够——它只免费用，"仍需满足忠诚"；本卡是两项全免）。
        /// </summary>
        FreeCastSpellAndShadow,
        /// <summary>
        /// 【XQ 批2·2026-10-31】来源卡**所在地区内的所有角色**（不分敌我）**不能发动触发/行动能力**
        /// （XQ001 联会禁音使「持续：只要…未横置，所有本地区的**角色**不能发动**触发能力和行动能力**」）。
        ///
        /// `Param` ＝能力类型清单，`,` 分隔：`"触发,行动"`（本卡写法）、`"行动"`、`"触发"`；**空＝两者都封**。
        /// 声明方式：**`Timing = Continuous`** ＋ `Scope = AreaZone` ＋ 本标记 ＋（可选）`PrereqSpec{SelfUntapped}`
        /// ——"只要未横置"由前提机制实时重判（横置恢复、重置再封），不需要卡脚本自己挂。
        /// ⚠ **必须是 `Continuous`，不能写 `Static`**（2026-11-03 实测）：本标记是"登记表类"静止规则，
        /// `SetStaticRuleRegistrations` **只在 `RegisterPersistent` 的 Continuous 分支被调用**；
        /// 写成 `Static` 只会 `AddStaticFlag`、登记表恒空 ⇒ **完全不生效且没有任何报错**
        /// （日志里只有「⊘ 静止效果 … ← AbilityLockInArea」，没有「⊘ 能力封锁登记」）。
        /// 与 `SkipAreaCombat`(JC098) / `ExcludeCovertPower`(JC023) / `BlockPlayCategory`(XQ022) 同款。
        ///
        /// **语义是"发动不了"，不是"发动了没效果"**（两者对堆叠/响应窗口的影响完全不同）：
        ///  · 行动能力：`ActivateEligibility.GetEligibleAbilities` 里 **不生成候选**（UI 不亮、点了也不入堆叠）；
        ///  · 触发能力：`TriggerRegistry` 收集时 **根本不入堆叠**（不占优先权窗口、不给人响应机会）。
        ///
        /// **作用范围按"卡当前所在地区"实时判定**（不是登记时的地区快照）⇒ 来源卡移动换区、被封卡移动换区
        /// 都会自动跟随；来源卡离场/前提丧失 ⇒ `SetStaticRuleRegistrations` 注销。
        /// ⚠ 只管**角色**（卡文"所有本地区的角色"）；暗藏者/附属上的能力不受影响。
        /// </summary>
        AbilityLockInArea,
        /// <summary>
        /// 【XQ 批2·2026-10-31】**双方玩家都不能打出指定类别**的牌
        /// （XQ022 州议员贝伦·希恩斯「持续：只要…未横置，双方玩家就不能打出事务牌」）。
        ///
        /// `Param` ＝卡类别清单，`,` 分隔：`"事务"`（本卡写法）、`"事务,附属"`；空＝不封锁（无效声明）。
        /// 类别取值同 `CardCategory` 的中文名：`角色` / `事务` / `附属` / `地区` / `任务`（未登记名 **fail-loud** 打日志并忽略该名）。
        /// 声明方式与 `AbilityLockInArea` 同款（**`Continuous`** ＋ 本标记 ＋ 可选 `SelfUntapped` 前提；
        /// 写 `Static` 会让登记表恒空、规则静默失效——原因见 `AbilityLockInArea` 的注释）。
        ///
        /// **作用域是全局**（卡文写"双方玩家"，不按地区、不分归属）——这也是它必须是独立 StaticKind
        /// 而不是 `AbilityLockInArea` 的一个参数的原因：一个是地区内某类卡的能力，一个是全场某类牌的打出。
        /// 消费点＝`TurnManager.PlayCard` 的第一道规则校验（在原子锁/行动权校验之前，尽早拒绝）。
        /// ⚠ 只封**打出**；"以效果放置进场"不走 `PlayCard`，不受影响（与卡文"不能打出"一致）。
        /// </summary>
        BlockPlayCategory,
        /// <summary>
        /// 【WM018-3·2026-11-30】「持续：**所有墓地中的牌**不能成为卡牌或能力的目标，不能在墓地中
        /// 发动行动和触发能力。角色或附属不能从墓地进场」（WM018 镇魂曲，结附于本方秘社）。
        ///
        /// 语义是**全局规则锁**（不分敌我、不分地区、不限来源控制者），不是"来源卡附近"的局部规则——
        /// 这也是它必须是独立 StaticKind 而不是 `AbilityLockInArea` 的一个参数的原因：
        /// 后者按地区匹配角色，而墓地根本没有地区维度。
        ///
        /// 声明方式：**`Timing = Continuous`** ＋ 本标记 ＋ `Scope = AttachTarget`（WM018 是结附卡）。
        /// ⚠ 写 `Static` 会让登记表/`ActiveDeclarations` 都看不到 ⇒ 规则静默失效（与 `AbilityLockInArea` 同一个坑）。
        ///
        /// 判定单一实现＝`EffectEngine.IsGraveyardLocked()`（扫 `ActiveDeclarations`，一处判据四道门禁共用）：
        ///  ① **目标资格**：`TargetValidity.EvaluateOne` 对**在墓地**的实例直接判非法
        ///     （取目标阶段就不给候选，结算复检同样拦——两侧同源，不会出现"能选不能用"）；
        ///  ② **墓地行动**：`EffectEngine.ActivateAbility` 的来源卡在墓地 ⇒ 拒绝发动
        ///     （`Scope = Graveyard` 的墓地行动如 CQ027／LC026／WM081 全部适用）；
        ///  ③ **墓地触发**：`TriggerRegistry` 收集时跳过**本来就在墓地**的来源卡
        ///     （**用户 2026-11-30 裁定**：死亡瞬间产生的触发**不受影响**——死亡事件的时点早于"在墓地中"，
        ///     因此 `OnCardDied` 这一支照常收集；而"进入墓地时触发"（转生 WM071）属于在墓地中发动 ⇒ 被封）；
        ///  ④ **从墓地进场**：`ZoneManager.MoveToArea` / `MoveToAttachedZone` 的来源区是墓地 ⇒ 拒绝
        ///     （角色或附属不能从墓地进场；封印（`MoveToSealedZone`）不算"进场"，不受影响）。
        /// </summary>
        GraveyardCardsLocked,
        /// <summary>
        /// 【WM067-2·2026-11-30】「持续：只要尖鸣突变体未**横置**，**双方卡牌上的隐秘能力框视作空白**」。
        ///
        /// **用户 2026-11-30 裁定＝「两者都封」**（"隐秘能力框"是整块能力框，不是只看那个 +N 数字）：
        ///  ① **隐秘对抗计分**：所有展示牌的「隐秘：+N」（`PlayerTemplate.SecretValue`）与
        ///     有条件隐秘值（`SecretValueConditional`）都按 **0** 计
        ///     —— 消费点 `EffectEngine.ScoreSecretDuelCard` → `SecretDuelRule.ScoreWith(..., blankSecretBox)`；
        ///  ② **「【隐秘】X」条件授予**：任何以「本方秘社有【隐秘】标志」为前提的持续授予（`PrereqSpec
        ///     `{Kind=CouncilMark, Param=隐秘}`）在此期间**不成立**
        ///     —— 消费点 `EffectEngine.EvaluatePrereq`。
        ///
        /// 为什么单独一个 StaticKind：`PrereqSpec` 是**逐卡**的声明结构，没有任何字段能表达
        /// "全局把这些框当空白"，硬塞一个参数会让"谁被谁抑制"变成隐式耦合。
        ///
        /// 声明方式：**`Timing = Continuous`** ＋ `Scope = AreaZone` ＋ 本标记 ＋ `PrereqSpec{SelfUntapped}`
        /// （"只要未横置"由前提机制实时重判：横置即恢复、重置再封，卡脚本不需要自己挂）。
        /// ⚠ 写 `Static` 会让它进不了 `ActiveDeclarations` ⇒ 规则静默失效。
        /// ⚠ `EvaluatePrereq` 里查询本标记时必须带**递归护栏**（`_secretBoxScanGuard`）：
        /// `IsSecretBoxBlanked` 自身要扫 `ActiveDeclarations`，而那条路径又会调 `EvaluatePrereq`。
        /// </summary>
        BlankSecretAbilityBox,
        /// <summary>
        /// 【XQ 批K·2026-11-04】来源卡**自己**受到的**非战斗伤害**被防止
        /// （XQ006 入梦的费南迪尔「防止…将受到的所有**非战斗**伤害」）。
        ///
        /// 与 `ActionVerb.PreventDamage`（JC078 光能盾）的分工：
        ///  · `PreventDamage` ＝ **一次性的、按回合**的护盾（挂 `TimedMod{Kind="DamageShield"}`，回合结束失效），
        ///    且它防的是"全部伤害"，没有伤害类型维度；
        ///  · 本标记 ＝ **持续型**（来源卡在场就一直有效，离场/前提丧失由 `SetStaticRuleRegistrations` 注销），
        ///    且**只管非战斗伤害**——战斗伤害分配（`CombatManager`）照常落地。
        ///
        /// 声明方式与 `AbilityLockInArea` 同款：**`Timing = Continuous`** ＋ 本标记
        /// （写 `Static` 只会 `AddStaticFlag`，登记表恒空 ⇒ 规则静默失效）。
        /// 消费点＝`CardManager.DamagePreventer` 的装配（`GameInitializer`）→ `EffectEngine.IsNonCombatDamagePrevented`；
        /// "本次是不是战斗伤害"由 `CardManager.CurrentDamageIsCombat` 提供（`CombatManager` 分配伤害时置位）。
        /// ⚠ 创伤（`isTrauma`）不是伤害 ⇒ 本规则**不防止**创伤（与灵体/光能盾同一口径）。
        /// </summary>
        PreventNonCombatDamage,
        /// <summary>
        /// 【XQ 批L·2026-11-04】来源卡**所结附的地区**：向其秘密派遣的费用 +N（XQ025 监控探头
        /// 「只要监控探头未横置，玩家向其**所结附的地区**进行秘密派遣所需的费用额外增加 1」）。
        /// `StaticEffect.Param` ＝ N（缺省 1）。对**所有玩家**生效（卡文写"玩家"，不限敌我）。
        /// 声明方式与 `AbilityLockInArea` 同款：**`Timing = Continuous`** ＋ 本标记（写 `Static` 会静默失效）；
        /// "未横置"由同一 `EffectData` 的 `PrereqSpec{SelfUntapped}` 表达。
        /// 消费点＝`TurnManager.DeployCovert`（权威扣费）＋ `DeployCovertEligibility`（UI 高亮），
        /// 两处共用 `EffectEngine.DeployCovertExtraCost(playerId, areaUid)`，**不要各算一份**。
        /// 匹配按来源卡**当前** `ZoneDetailId`（结附于地区时即该地区），故来源移动/换附自动跟随。
        /// </summary>
        DeployCovertCostPlus,
        /// <summary>
        /// 【LC 秘社批2·2026-11-08·MSLC05 劣地长老】「持续：若你手牌数量比对手的更多，则**所有黄昏地区**
        /// 略过战斗对抗步骤」。
        ///
        /// 与 `SkipAreaCombat`（JC098：**来源卡所在地区**略过）的两个差别，也是必须分开一个种类的原因：
        ///  · **作用域是"某类地区"而不是"来源所在地区"** —— 来源是**秘社卡**（在秘社区），
        ///    根本没有 `ZoneDetailId`，`SkipAreaCombat` 那套"按卡当前所在地匹配"完全用不上；
        ///  · **带全局前提**（手牌数比对手多）—— 前提由同一 `EffectData` 的 `Condition` 表达，
        ///    查询时**实时求值**（手牌数每时每刻在变，不能登记时就判死）。
        ///
        /// `StaticEffect.Param` ＝ `"<对抗名>[;<地区子类别>]"`：
        ///  · 对抗名同 `SkipAreaCombat`（`战斗` / `调查` / `势力`，`,` 可组合；缺省 `战斗`）；
        ///  · 地区子类别空 ⇒ **所有地区**；非空 ⇒ 只要该地区具有这个子类别（`AreaManager.AreaHasSubCategory`，
        ///    本卡＝`黄昏`）。
        ///
        /// 声明方式：**`Timing = Continuous`** ＋ 本标记（写 `Static` 会让登记表恒空、规则静默失效，
        /// 与 `AbilityLockInArea` 同一个坑）。
        /// 消费点＝`EffectEngine.AreaSkipsCombat` 的第三来源（前两个是常驻静止规则与"本回合时效登记"）。
        /// </summary>
        GlobalAreaCombatSkip,
        /// <summary>
        /// 【⑯ 动态防御力·2026-11-11 用户裁定】来源卡的**当前防御力＝某动态值**
        /// （ZHJZ065「持续：其防御力等于葛丽特和汉塞尔上封印着的牌的数量」／
        ///  JZ018-5「冬将军的防御力等于本方仙灵角色数量」／
        ///  JZ073-2「道祖神的防御力等于其所结附地区上的本方势力标志数量」）。
        ///
        /// **为什么必须是新的 StaticKind 而不是 `EffectGrant{Kind="Attribute",Value="防御",Amount=N}`**：
        /// 那个通道是「**±N 修正**」且 `Amount` 只有**常量**——既表达不了"等于"（那是替换基准，不是叠加），
        /// 也表达不了"随局面实时变化"（封印牌数/场上仙灵数/地区标志数每时每刻在变）。
        ///
        /// `StaticEffect.Param` ＝**取值表达式**（`EffectValueResolver` 语法，与 `ScaleExpr` 同一套）：
        ///  · ZHJZ065：`计数:封印牌:自身`
        ///  · JZ018-5：`计数:区域:争夺区:角色:自己:仙灵`（第 6 段＝子类别过滤，见该表达式文档）
        ///  · JZ073-2：`计数:地区标志:自己:本地区`（附属卡的"本地区"＝其所结附地区）
        ///
        /// 求值结果写在 `CardInstance.DynamicDefenseOverride`（**基准覆盖**，不是 ±N），
        /// 由 `RebuildAttributeFields` 优先采用 ⇒ 已授予的「防御」属性与「防御力标志」仍照常叠加
        /// （与 XQ007 圣水"成为1"同一口径：成为某值之后仍可被其他改变防御力的能力影响）。
        ///
        /// 声明方式：`Timing = Static` ＋ 本标记（静止规则按生效区登记；写 `Continuous` 不会报错，
        /// 但那条通道不读 `StaticEffects`，会**静默失效**）。
        /// 生命周期：唯一写入口＝`EffectEngine.RefreshDynamicDefense`——登记时算一次，之后由
        /// `ReevaluatePrereqs`（任何局面变化都会走到）按登记集合重算；注销/离场/转变时复位成 -1。
        /// </summary>
        DefenseSetByDynamic,
        /// <summary>
        /// 【NP57·2026-11-17】**按每张目标卡自己的标志数、双向缩放防御力**（群体·本/敌分别定号）。
        /// 卡文出处：XG016 计时人戴森·帕佐
        /// 「持续：在本方角色上每有一个时间标志，该本方角色就获得+1防御力。
        ///        在敌方角色上每有一个时间标志，该敌方角色就获得-1防御力。」
        ///
        /// **为什么不能复用两条既有通道**：
        ///  · `EffectGrant{Kind=Attribute, Value="防御", Amount=N}` ＋ `PrereqSpec.ScaleExpr` —— `ScaleExpr`
        ///    求值上下文是**来源卡**（`计数:卡上标志:时间标志:自身` 读的是**来源卡自己**的标志），
        ///    而卡文要的是**每张目标卡按它自己的标志数**各自缩放 ⇒ 缩放基数不在一条效果里。
        ///  · `DefenseSetByDynamic` —— 那是"**成为** N"（替换基准），卡文是"**获得 +N**"（叠加），且同样只作用于自身。
        ///
        /// `StaticEffect.Param` ＝ `"标志名:归属:符号"`（`:` 分隔，三段都必填）：
        ///  · 标志名：卡上标志名（如 `时间标志`，与 `CardInstance.Counters` 的键一致）；
        ///  · 归属：`本方`（与来源卡**同一控制者**）/ `敌方`（**不同控制者**）/ `双方`；
        ///  · 符号：`+1` / `-1`（每有一个标志的增减量，缺省或非法 ⇒ fail-closed 跳过本标记并告警）。
        /// 一张卡的两个方向**各自一条** `StaticEffect`（本方 +1 与 敌方 -1 方向相反，不是一条效果的缩放）。
        ///
        /// **有效期＝读时实时**：`EffectEngine.RefreshMarkerScaledDefense` 把所有声明者算出的增量写进
        /// 每张受影响卡的 `CardInstance.MarkerDefenseDelta`（`RebuildAttributeFields` 在"防御力标志"之后、
        /// "创伤削减"之前叠加），因此标志增减、来源进场/离场、控制者变更都会自动跟随
        /// （`AddCounter`/`RemoveCounter` 与进场/离场都会走到 `ReevaluatePrereqs`）。
        /// ⚠ 不要改成"遍历一次写死属性"——那样标志变化后不会跟随（本类所有持续形态的共同红线）。
        /// </summary>
        DefensePerMarkerBySide,
        /// <summary>双方玩家仅在抓牌步骤可抓牌；不影响不计抓牌的取牌。按效果生效区查询，不登记额外运行态。</summary>
        BlockDrawOutsideDrawStep,
        BlockOwnDeckSearch,
        /// <summary>本卡处于封印区且直接封印于地区时，该地区略过 Param 指定的对抗（调查/战斗/势力）。</summary>
        SkipSealingAreaCombat,
        /// <summary>阻止由对手控制的卡牌或能力使本方从手牌弃牌。</summary>
        BlockEnemyEffectDiscard,
        /// <summary>
        /// 【CQ-F03·CQ030】持续：除非是敌方玩家的行动步骤，否则所有敌方暗藏者不能付费翻面。
        /// 仅限制玩家付费现身通道（`RevealCovert` / 额外费用现身 / 客户端资格），不限制效果翻面（`Uncover`）。
        /// </summary>
        EnemyCovertPaidRevealOnlyInOwnActionStep,
        /// <summary>
        /// 【CQ-F06·MSCQ02】持续：如有地区上有四个或更多时间标志，毁灭该地区。
        /// Param 可选填写阈值（缺省 4）；由时间标志变更与移动重算入口统一驱动，幂等检查未毁灭地区。
        /// </summary>
        DestroyAreaAtFourTimeMarkers,
        /// <summary>
        /// 【BH 批4·BH043 蒂亚戈（BH-R08 裁定 A）】**不能被锁定**：仅在放置标志动作层（`CardManager.AddCounter`）
        /// 拦截 `"锁定标志"` / `"锁定标记"`，不阻止本卡成为放置锁定标志卡牌或能力的目标。
        /// </summary>
        CannotBeLocked,
        /// <summary>抓牌前可将封印在本附属上的一张牌置于手中，替代整次抓牌。Param 标记请求的能力 ID。</summary>
        ReplaceDrawWithOwnSealedCard,
        /// <summary>锁定已结附于角色的来源自身主动移动，宿主移动时照常携带。</summary>
        CannotMoveWhileAttached,
        /// <summary>本方秘社封印的每张精神锚点在效果计数时算两张。</summary>
        DoubleCouncilSpiritAnchors,
        // CannotBeTarget,  // 未来：不能成为目标
        // CannotBeTapped,  // 未来：不能被横置
    }

    /// <summary>单条静止/禁止效果（D19-⑤）。挂在 EffectData.StaticEffects，由 RegisterPersistent 置位到 CardInstance.StaticFlags。</summary>
    [GlobalClass]
    public partial class StaticEffect : RefCounted
    {
        [Export] public StaticKind Kind { get; set; } = StaticKind.CannotBeAttached;
        /// <summary>可选参数（如限定某种附属类型）；默认空=对所有适用。</summary>
        [Export] public string Param { get; set; } = "";
    }

    /// <summary>持续效果前提的结构化表达（D19-② 打通：替代原文本 ContinuousPrereq 占位）。
    /// 用于"若你的资产区具有【心心】(心灵领域忠诚≥2)"这类条件持续效果，避免解析中文文本。</summary>
    [GlobalClass]
    public partial class ContinuousPrereqSpec : RefCounted
    {
        /// <summary>前提种类。目前支持：DomainLoyalty（某领域忠诚≥阈值）。</summary>
        [Export] public PrereqKind Kind { get; set; } = PrereqKind.None;
        /// <summary>领域（仅 DomainLoyalty 用）。</summary>
        [Export] public MagicDomain Domain { get; set; } = MagicDomain.Mind;
        /// <summary>所需最低点数（DomainLoyalty 用）。</summary>
        [Export] public int Amount { get; set; } = 0;
        /// <summary>统计区域（DomainLoyalty 用，默认资产区）。</summary>
        [Export] public CardZone Zone { get; set; } = CardZone.AssetZone;
        /// <summary>是否按忠诚点数线性缩放授予量（D19 扩展，JC018 用）。
        /// false（默认）= 布尔开关：忠诚≥Amount 才授予，授予量取 ContinuousGrants.Amount。
        /// true = 线性计量：授予量 = ContinuousGrants.Amount × 当前领域忠诚点数 N（N=0 视为未满足）。
        /// 例：JC018「每有一个【心】获得一个黑刀」= DomainLoyalty(Mind) + ScaleByLoyalty=true + Attribute=战斗。</summary>
        [Export] public bool ScaleByLoyalty { get; set; } = false;

        /// <summary>【P3·B】前提的附加参数（如 `AreaMarkOwner` 的归属：`"自己"`/`"对手"`；空＝自己）。</summary>
        [Export] public string Param { get; set; } = "";

        /// <summary>
        /// 【P3·F】**按计数缩放的持续授予**：取值表达式（复用 `EffectValueResolver` 的语法），
        /// 求出的 N 既是授予倍数（每条 `ContinuousGrant.Amount × N`），也是"前提是否满足"的判据（N&gt;0 才算前提成立）。
        /// 例：JC037 `计数:区域:争夺区:暗藏者:自己`（每操控一个暗藏者 → 一个黑眼）；
        ///     JC045 `计数:卡上标志:时间标志:自身`；JC109 `计数:封印牌:自身`。
        /// 与 `ScaleByLoyalty` 的区别：后者固定按"领域忠诚"缩放，本字段按任意已登记表达式缩放。
        /// </summary>
        [Export] public string ScaleExpr { get; set; } = "";

        /// <summary>
        /// 【NP53·2026-11-17】**持续前提的"或"组合**：本字段非空时，`Kind`（以及 `Param`/`Amount`/`ScaleExpr`）
        /// 一律改由本字段决定，判"任一子前提成立即成立"。
        ///
        /// 背景：卡文里"若位于 A、B 或 C"是**一条**效果（XG036 保留地猎人「若位于荒野、山脉或已毁灭的地区」），
        /// 而 `PrereqKind` 一次只能表达一个判据。若拆成两条效果各写一个前提，两条件同时成立时
        /// **授予量会翻倍**（XG036 会拿到两个［黑眼］），所以只能在前提层做"或"。
        ///
        /// 语义要点：
        ///  · **缺省 `null` ⇒ 旧行为逐字不变**（所有既有卡不受影响）；
        ///  · 子前提为空数组、或数组里全是 `null` ⇒ 判为**不满足**（fail-closed，不当作"无条件"）；
        ///  · 子前提之间**不做任何合并**——任一条成立就返回 true，授予量仍取本效果自己的 `ContinuousGrants`；
        ///  · 子前提递归求值，**允许嵌套**（但不要写出自引用环）。
        /// 判定实现＝`EffectEngine.EvaluatePrereq` 的 `AnyOf` 分支（唯一入口）。
        /// </summary>
        [Export] public Array<ContinuousPrereqSpec> AnyOf { get; set; } = null;

        /// <summary>
        /// 【P3·图标镜像】持续授予的**来源改写**：本效果不取 `ContinuousGrants`（卡脚本静态声明），
        /// 而是**镜像"被封印在本卡上的角色牌"能力栏内的所有能力图标**（JC066 封魔瓶瑟琳娜）。
        /// 语义：逐张读取封印在本卡上的**角色牌**的**印刷能力图标**（调查/战斗/势力 + 先手三项），
        /// 按既有图标→属性映射（`EffectEngine.IconToAttribute`）汇总后**额外授予本卡**（与自身图标叠加）。
        /// 授予量随封印牌集合变化 → 封印落地（`TurnManager.SealCard`）/ 任意换区（`ZoneManager.FireMoved`）
        /// 触发的 `ReevaluatePrereqs` 会**撤销重算**（不依赖 `ScaleExpr` 的 N&gt;0 门槛，前提恒为常驻）。
        /// </summary>
        [Export] public bool MirrorSealedIcons { get; set; } = false;

        /// <summary>
        /// 【BH 批3·BH018 异化鳄龟】`PrereqKind.AreaHasOtherFriendlySubCategory` 是否**包含来源卡自身**。
        /// 缺省 `false`（既有「其他本方某类角色」语义逐字不变）；`true` 时用于「若本地区有本方某类角色」（不排除自身）。
        /// </summary>
        [Export] public bool IncludeSelf { get; set; } = false;
    }

    /// <summary>【P3·K5】"**自本方卡牌上移除一个（时间）标志**"作**发动代价**的声明（JC044 灾难使者
    /// 「行动，自本方卡牌上移除一个时间标志：遏制1」）。
    /// 口径（用户 2026-09，§7.4b A17/A27）：
    ///  · "移除一个时间标志"**就是发动代价**（不当作效果步骤）；
    ///  · 由**发动者自主选择**移除**哪张卡**上的标志（有 UI → 选择窗口；无 UI → 确定性兜底取第一个合法候选）；
    ///  · 代价在**入堆叠之前**支付（与"横置本角色/牺牲本角色"同一代价阶段）；**无合法候选 → 拒绝发动、无副作用**。
    /// 候选口径：**该发动者控制**、**在场上**（争夺区 ∪ 附属区）、带指定标志（合计 ≥ `Amount`）的卡。
    /// 判定单一实现＝`EffectEngine.GetCounterCostCandidates`（候选侧与权威侧共用，不会分叉）。
    /// </summary>
    [GlobalClass]
    public partial class CounterCostSpec : RefCounted
    {
        /// <summary>标志名白名单（卡库对同一概念存在多种写法，如 `"时间标志"` / `"时间标记"`）；命中任一即算。</summary>
        [Export] public Array<string> Markers { get; set; } = new Array<string>();

        /// <summary>需要移除的数量（缺省 1）。`AmountByPlayerChoice=true` 时本字段被忽略（按玩家选择的数量）。</summary>
        [Export] public int Amount { get; set; } = 1;

        /// <summary>
        /// 【P3·K5·JC055②】**移除数量由玩家选择**（"自本方卡牌上移除 **X** 个时间标志"）：
        /// 候选＝本方场上带该标志（≥1）的卡；**X ≥ 1**（用户口径 A30 补充：**不允许为 0**＝至少移除一个），
        /// 上限＝本方场上该标志总数；交互＝"点一张卡即记录用 1 点 → 确认后移除"（A30）。
        /// 支付在**入堆叠之前**；无候选 / 分配总和为 0 / 指定卡不合法 → 拒绝发动且无副作用。
        /// 支付的数量作为本次结算的 X（`ValueExpr="代价数量"` 读取，见 `EffectValueResolver`）。
        /// </summary>
        [Export] public bool AmountByPlayerChoice { get; set; } = false;

        /// <summary>恰好移除 Amount 个标志，允许从不同的合法卡牌分担。</summary>
        [Export] public bool SplitAmountAcrossCards { get; set; } = false;

        public bool RequiresAllocation => AmountByPlayerChoice || SplitAmountAcrossCards;

        /// <summary>标志支付来源的有效卡牌大类。None 沿用原先区域候选。</summary>
        [Export] public CardCategory SourceCategories { get; set; }

        /// <summary>
        /// 【P04·2026-11-13】**候选只限来源卡自身**（卡文写"自**面壁苦修**上移除…"这类点名本卡的代价）。
        /// 缺省 false ⇒ 沿用旧语义（本方场上带该标志的卡任选其一），旧卡行为逐字不变。
        /// 用途：XQ032 面壁苦修「移除至少四个冥想标志」——只数它自己身上的标志，**别的卡的标志不能代付**。
        /// </summary>
        [Export] public bool SelfOnly { get; set; } = false;
        /// <summary>仅允许从发动者当前秘社移除标志。</summary>
        [Export] public bool CouncilOnly { get; set; }

        /// <summary>
        /// 【P04·2026-11-13】`Amount` 是**下限**（卡文"移除**至少**四个"），可以移除更多（上限＝卡上实际持有）。
        /// 未指定数量时按 `Amount` 支付（确定性兜底＝最小值，正好满足"至少"）；
        /// 发动方经 `ActivateAbility(counterCostAllocation)` 指定数量时取 `max(Amount, 指定值)` 并夹到持有量。
        /// 缺省 false ＝恰好 `Amount` 个（旧语义）。
        /// </summary>
        [Export] public bool AtLeast { get; set; } = false;

        /// <summary>
        /// 【P04·2026-11-13】标志代价付清后，把**来源卡**移入该区域——与标志移除构成**同一次入堆叠前支付**
        /// （卡文"…，将面壁苦修置入你的计分区：抓三张牌"里的"置入计分区"是代价的一部分，不是结算动作）。
        /// 空串＝无此分量（旧语义）。支持的落点见 `ZoneManager` 的区域名（本轮只用 `计分区`）。
        /// 纪律：**先完成全部预检**（标志是否够、区域是否可解析）再提交；预检不过 ⇒ 一个标志都不移、卡也不动。
        /// </summary>
        [Export] public string MoveSourceToZone { get; set; } = "";
    }

    /// <summary>
    /// 【P3·K22】"**牺牲一个角色**"作为**发动/打出的代价**（用户 2026-09 口径）：
    ///  · **由效果发动者自己选择**被牺牲的角色（UI 弹选择窗；无 UI/headless 走确定性兜底＝第一个合法候选）；
    ///  · **除非卡文明确写了"暗藏者"，否则不能牺牲暗藏者**（`AllowCovert`）；
    ///  · **牺牲＝死亡**：走 `CardManager.ResolveDeath(cause: Sacrifice)` → **正常触发死亡时机**；
    ///  · 代价在**入堆叠之前**支付（与"横置本角色/牺牲本角色"同一代价阶段）。
    /// 判定单一实现＝`EffectEngine.GetSacrificeCandidates` / `IsLegalSacrifice`，候选侧与权威侧共用（不会分叉）。
    /// </summary>
    [GlobalClass]
    public partial class SacrificeCostSpec : RefCounted
    {
        [Export, System.ComponentModel.DefaultValue(false)]
        public bool RequireAsset { get; set; }
        /// <summary>【BH019】候选改为本方附属区（`CardZone.AttachedZone`），用于「牺牲任意数量名为鲜血的附属」。</summary>
        [Export, System.ComponentModel.DefaultValue(false)]
        public bool RequireAttachment { get; set; } = false;
        /// <summary>【BH019】精确卡名筛选（空＝不限；如 `"鲜血"`，同时匹配 `BQ040_xianxue` 与 `XQ014_xianxue`）。</summary>
        [Export, System.ComponentModel.DefaultValue("")]
        public string CardName { get; set; } = "";
        /// <summary>子类别白名单（空＝不限）；命中"打印或运行期获得的子类别之一"即可（如 JC038「吸血鬼或奴仆角色」）。</summary>
        [Export] public Array<string> SubCategories { get; set; } = new Array<string>();
        /// <summary>候选限定在**来源卡所在地区**（JC094「牺牲**本地区**的另一个角色」）。</summary>
        [Export] public bool LocalZone { get; set; } = false;
        /// <summary>排除来源卡自身（卡文写"**另一个**角色"时置 true）。</summary>
        [Export] public bool ExcludeSource { get; set; } = false;
        /// <summary>是否允许牺牲**暗藏者**（口径：除非卡文明确写"暗藏者"，否则 false）。</summary>
        [Export] public bool AllowCovert { get; set; } = false;
        /// <summary>是否要求候选**已横置**（预留：如"牺牲一个已横置的角色"）；默认 false＝不限。</summary>
        [Export] public bool RequireTapped { get; set; } = false;
    }

    /// <summary>
    /// 【NP48·2026-11-17】**牺牲 N 个角色**作为**发动代价**（CQ027 骨根灵主「墓地行动，牺牲三个角色：…」）。
    ///
    /// 与 `SacrificeCostSpec`（牺牲**一个**）的分工：那一个是既有语义、被既有卡逐字依赖，
    /// **不给它加数量字段**（加了就会出现"给单牺牲写了 3、却只牺牲 1 个"这种静默降级）。
    /// 本类只多一个 `Count`，其余**全部复用** `Detail`（候选口径与 `SacrificeCost` 同源，
    /// 判定仍走 `EffectEngine.GetSacrificeCandidates` / `IsLegalSacrifice`，不会出现
    /// "这里能牺牲暗藏者、那里不能"）。
    ///
    /// 支付时机与其它代价一致：`EffectEngine.ActivateAbility` 的代价段（**入堆叠之前**、不可被响应）；
    /// 候选不足 `Count` ⇒ **拒绝发动**（不是"先付几个再想办法"）且不产生任何副作用。
    /// 牺牲走 `CardManager.ResolveDeath(cause: Sacrifice)` 统一出口 ⇒ 死亡时机照常触发。
    /// </summary>
    [GlobalClass]
    public partial class SacrificeManyCostSpec : RefCounted
    {
        /// <summary>需要牺牲的**个数**（缺省 1；&lt;1 按 1 处理，避免"零代价"被误写出来）。</summary>
        [Export] public int Count { get; set; } = 1;

        /// <summary>候选细则（子类别白名单 / 本地区 / 排除自身 / 是否允许暗藏者 / 需已横置）——与单牺牲完全同一套。</summary>
        [Export] public SacrificeCostSpec Detail { get; set; } = new SacrificeCostSpec();
    }

    /// <summary>
    /// 【NP06-B·2026-11-15·CQ020】`ExtraCostKind.ConditionalDiscount` 的**条件种类**（方案 A）。
    ///
    /// 背景：减费既有三条通道都不覆盖"**手牌中的卡为自身按场上条件改价**"
    /// （玩家级时效栈＝时长限定；`ContinuousCostMod` 只在来源卡在场时登记；`DynamicDiscount` 只吃计数表达式）。
    /// 本枚举把"条件看什么"从"只看出牌目标的子类别"扩成可选项，**默认 `None` ⇒ 旧卡行为逐字不变**。
    /// </summary>
    public enum ExtraCostDiscountCondition
    {
        /// <summary>未声明：沿用旧语义（若 `ConditionSubCategory` 非空则看**打出目标**是否具有该子类别）。</summary>
        None,
        /// <summary>打出目标具有 `ConditionSubCategory` 子类别（LC009 口径，显式声明时与 `None` 等价）。</summary>
        SubCategory,
        /// <summary>控制者操控名为 `ConditionParam` 的**正面非暗藏角色**（任意地区；CQ020「阿瓦隆隐士」）。</summary>
        ControlsNamedCharacter,
        /// <summary>控制者操控具有 `ConditionParam` 子类别的正面角色（逗号＝并集；与持续前提 `ControlsSubCategoryCharacter` 同一判据）。</summary>
        ControlsSubCategoryCharacter,
        /// <summary>控制者当前操控本方登记的正面在场核心角色。</summary>
        ControlsOwnCore,
    }

    /// <summary>
    /// 【P3·K10】**额外费用**的种类（**用户 2026-09 口径 A21–A24 / A32 批**，见 `ExtraCostSpec`）。
    /// 额外费用是**打出这张牌本身的费用之一**：在"打出付费阶段"支付、**卡入堆叠之前**付清、
    /// **不在堆叠里结算、不可被响应**（用户口径，类比万智牌的额外费用）。
    /// </summary>
    public enum ExtraCostKind
    {
        None,                // 未声明（不启用）
        /// <summary>JC049 深渊细语「额外费用：牺牲一个角色」——**必须支付**；**无合法牺牲对象则不能打出**。
        /// 牺牲者由**打出者自己选择**（A1：未写"暗藏者"→ 不可牺牲暗藏者；牺牲＝死亡，照常触发死亡时机）。</summary>
        SacrificeCharacter,
        /// <summary>【XQ 批H5·2026-11-03】XQ050 电磁风暴「额外费用：牺牲一个资产」——**必须支付**；
        /// 候选＝**本方资产区**的卡（`CardZone.AssetZone`，不筛朝向/子类别）。
        /// **无候选 ⇒ 该卡不能打出**（与 `SacrificeCharacter` 同一纪律）。牺牲者由**打出者自己选择**。
        /// ⚠ 与 `SacrificeCharacter` 的差别**只有候选集合**：本项**不读** `Sacrifice` 细则——资产没有
        /// "地区/子类别/横置/暗藏者"这些角色专有语义，套用只会得到恒空的候选。
        /// 牺牲走 `CardManager.ResolveDeath(Sacrifice)`：资产区不属"场上三区"，故按既有口径
        /// **只移入墓地、不广播死亡触发**（与 `SacrificeChoice` 的「资产」分支完全一致）。
        /// 被牺牲的这张卡由 `TurnManager` 记入 `StackEntry.ExtraCostCardUid`，结算时经
        /// `EffectEngine.NoteCostProduct` 播种成"代价产出的卡" ⇒ `ValueExpr="上一条动作卡:印刷费用"` 可取到 X。</summary>
        SacrificeAsset,
        /// <summary>JC081 亚洛尔「额外费用：展示任意数量手牌，每展示一张【圣贤】牌或具【圣】图标的牌，费用 -1」
        /// ——**可以不展示**（＝没有减免，全额支付照样能打出）；取消＝不打出、卡不入堆叠、**不扣任何费用**；
        /// 减免**一次性**（只作用于这一张）。</summary>
        RevealHandCards,
        /// <summary>JC135 余震「额外费用：支付 X 费」——X ＝**先选定的目标**的**印刷费用**
        /// （用户口径：先选目标再定 X；选 0 费附属则**不支付额外费用**、直接结算后续效果；
        /// 若合法目标的费用均大于可用费用则该卡不能打出）。</summary>
        PayTargetCost,
        /// <summary>
        /// 【LC 批B4·2026-11-07】LC009 辟邪十字架「额外费用：**若结附的目标是僧侣角色**，则辟邪十字架的
        /// 所需费用减少 2」——**条件式减费**，与上面三种「额外支付/额外牺牲」方向相反（本项是**减**）。
        ///
        /// 判定口径（用户 2026-11-07 原话：「我们不是打出牌优先要选一次目标吗…打出卡时候已经选了目标，
        /// **直接用这个打出时选择的目标**」）⇒ 直接读 `PlayCard` 传进来的 `targetCardUid`，
        /// 不做任何"延后绑定时再判"的特殊处理。`RevealCovert` 路径传 `null` ⇒ 恒不减免（现身不是"打出附属"）。
        ///
        /// 语义是「**若**…**则**减 N」：目标不满足 ⇒ 减 0、**照样能打出**（永不阻塞，与 `Mandatory` 无关）。
        /// 见 `ExtraCostSpec.ConditionSubCategory` / `DiscountAmount`。
        /// </summary>
        ConditionalDiscount,
        /// <summary>
        /// 【LC 批B4·2026-11-08】LC008 破除「额外费用：**横置任意数量的本方僧侣**，你每横置一个僧侣，
        /// 破除所需的费用就减少 1」——**可选多选 + 按数量线性减费 + 被选中的卡真的被横置**。
        ///
        /// 与 `RevealHandCards`（JC081）的差别：后者是「展示手牌」（不改变规则状态、只按合格张数减费），
        /// 本项是「横置场上角色」（**改状态**，且每张都合格）。用户 2026-11-07 拍板交互形态＝**弹窗多选**。
        /// 复用既有 `SelectHandCards` 多选窗 + `extraRevealUids` 入参（此时含义＝「额外费用多选 UID」），
        /// 支付阶段按本 Kind 把选中的卡 `SetTapped(true)`；未选＝全额支付、照样能打出（`Mandatory=false`）。
        /// 见 `ExtraCostSpec.TapSubCategory`。
        /// </summary>
        TapAnySubCategory,
        /// <summary>
        /// 【CQ003·2026-11-18】CQ003 空间转移术「额外费用：**你可以横置一个本方法师角色**」——
        /// **可选、恰好一个、且不减费**：支付后不解锁任何费用减免，而是解锁卡面后半句
        /// 「若你已支付额外费用，横置该角色」（效果侧读 `CardInstance.ExtraCostPaid`）。
        ///
        /// ⚠ 与 `TapAnySubCategory`（LC008）的区别是**两处语义**，不是数量：
        ///  · LC008 是「每横置一个减 1 费」，本项**一分钱都不减**；
        ///  · 本项支付后要留一个**可被效果读到的凭据**（`ExtraCostPaid`），LC008 没有任何后续消费方。
        /// 因此**不复用** `TapAnySubCategory` 加开关——那会让 LC008 的减费分支里多出一条"减 0"的旁路，
        /// 日后改其中一条极易把另一条带歪。
        ///
        /// 支付凭据的生命周期：打出成功时在实例上置 `ExtraCostPaid=true`（`CardInstance` 在卡回手牌/牌库时
        /// 自动清为 false，见其 `Reset` 注释）；事务卡结算时 `source` 仍是同一实例（只是在堆叠区），读得到。
        /// </summary>
        TapOneSubCategory,
        /// <summary>多张角色牺牲，数量为 SacrificeCount；0 表示任选 X（可为0）。复用多选费用入口。
        /// 【CQ012·2026-11-19】牺牲张数是否**等量减费**见 `ExtraCostSpec.DiscountEqualsSacrificeCount`。</summary>
        SacrificeMany,
        DynamicDiscount,
        /// <summary>
        /// 【CQ024·2026-11-19】CQ024 卡门「额外费用：**你可以支付 3**」——**固定金额法力**，
        /// 与 `PayTargetCost`（X＝目标印刷费用）的区别是"金额写死在卡上、与目标无关"。
        ///
        /// 为什么另开一项而不复用 `PayTargetCost`：后者第一件事就是取 `targetCardUid` 对应的实例，
        /// 没有目标时直接 `failReason = "需先选定目标"` 返回 false。CQ024 的额外费用**不依赖目标**
        /// （它是"付 3 点"这个动作本身），塞进 `PayTargetCost` 会让"没选目标就付不了费"，
        /// 而 CQ024 的额外费用是要在"选目标之前"就能被玩家决定的。
        ///
        /// 金额取 `ExtraCostSpec.FixedAmount`；`Mandatory=false` 表示"你可以"（不付照样打出，
        /// 只是不解锁后半句）。支付结果照留 `CardInstance.ExtraCostPaid` 凭据（与 `TapOneSubCategory` 同一条写入点，
        /// 必须在 `MoveCardToStackForPlay` **之后**写，否则被 `ResetToBaseState` 清掉）。
        /// </summary>
        PayFixedMana,
        /// <summary>
        /// 【NP75·2026-11-21】CQ014 盖罗涅的召令「**需要弃一张【红】牌作为额外费用**」——
        /// **手牌 · 按颜色 · 不展示**（用户 2026-11-21 裁定 Q2：「弃掉的自然是红的」，无需让对手确认颜色）。
        ///
        /// 与既有项的差别（为什么必须另开一项）：
        ///  · `RevealHandCards`（JC081）是**展示**、且按"合格张数减费"；本项是**弃**（进墓地，广播 `OnDiscard`），
        ///    既不展示也不减费；
        ///  · `TapOneSubCategory`（CQ003）作用于**场上角色**；本项作用于**手牌**；
        ///  · `CardCostSpec.Discard` 是**发动代价**（挂在效果上），本项是**打出这张牌的费用**（挂在模板 `ExtraCost` 上）。
        /// 颜色参数走 `ExtraCostSpec.DiscardColor`；只在特定来源区生效走 `ExtraCostSpec.OnlyWhenSourceZone`
        /// （CQ014 从手牌打出**不弃**、从墓地打出才弃）。
        /// </summary>
        DiscardColored,
        /// <summary>打出或付费现身前，选择并处理一张牌作为必付额外费用。</summary>
        PayOneCard,
    }

    /// <summary>
    /// 【P3·K10】**额外费用声明**（卡级，挂在 `PlayerCardData.ExtraCost` 上）。
    /// 与 `EffectData.SacrificeCost`（**发动代价**）的区别：本项是**打出这张牌的费用**，
    /// 由 `TurnManager.PlayCard` 在付费阶段处理（不是效果结算的一部分）。
    /// </summary>
    [GlobalClass]
    public partial class ExtraCostSpec : RefCounted
    {
        /// <summary>额外费用种类；`None` ＝ 不启用。</summary>
        [Export] public ExtraCostKind Kind { get; set; } = ExtraCostKind.None;
        [Export] public CardCostSpec CardPayment { get; set; }

        /// <summary>是否**必须**支付：JC049＝true（不满足则整张**不能打出**）；
        /// JC081＝false（不展示＝不减免，仍可全额打出）。</summary>
        [Export] public bool Mandatory { get; set; } = true;

        /// <summary>`RevealHandCards`：**合格牌**的筛选串（`CostModFilter` 语法）——每展示一张合格牌费用 -1。
        /// 例（JC081）：`组织:圣贤|域:神圣`（【圣贤】牌＝组织:圣贤；【圣】图标＝神圣领域图标）。</summary>
        [Export] public string RevealFilter { get; set; } = "";
        [Export] public int SacrificeCount { get; set; } = 0;
        /// <summary>
        /// 【CQ012·2026-11-19】`SacrificeMany`：牺牲的张数是否**等量减费**（每个牺牲的角色减 1）。
        ///
        /// 卡文出处：CQ012 深渊惧影盖罗涅「**额外费用：牺牲X个角色。打出或付费现身**深渊惧影盖罗涅的所需费用减少X」——
        /// 牺牲与减费是**同一个 X**（先由玩家选牺牲几个人，X 就定下来了），不是两笔独立代价。
        ///
        /// 为什么不复用 `DynamicDiscount`：后者的 `DiscountExpr` 是**在牺牲发生之前**求值的纯计数表达式
        /// （如"敌方有几个带某图标的角色"），而这里的 X 只能来自"玩家这次要牺牲几张"这个**选择结果**
        /// （`extraRevealUids.Count`，见 `TryResolveExtraCost` 的 `SacrificeMany` 分支）——
        /// 世界上不存在一个"当前局面里已经等于 X 的计数"。两条来源根本不同，硬塞进 `DiscountExpr` 只能瞎猜。
        ///
        /// 缺省 `false` ＝ **保持旧行为**（WM085 毛师的召唤「牺牲四个角色」只付代价、一分钱不减）。
        /// 与 `AppliesOnCovert` 的关系：`SacrificeMany` 分支本身**不看** `IsCovert`
        /// （代价与减费在打出/现身两条通道上同口径），故本卡**不需要**设 `AppliesOnCovert`。
        /// </summary>
        [Export] public bool DiscountEqualsSacrificeCount { get; set; } = false;
        /// <summary>
        /// 【BH019】`SacrificeMany`：每牺牲 1 张减少的费用（&gt;0 优先于 `DiscountEqualsSacrificeCount`，如 BH019＝2）。
        /// 缺省 0 ⇒ 回落旧逻辑（`DiscountEqualsSacrificeCount` 为 true 减 1，否则减 0）。
        /// </summary>
        [Export, System.ComponentModel.DefaultValue(0)]
        public int DiscountPerSacrifice { get; set; } = 0;
        /// <summary>【CQ024·2026-11-19】`PayFixedMana`：要额外支付的**固定金额**（卡文"你可以支付 3" ⇒ 3）。</summary>
        [Export] public int FixedAmount { get; set; } = 0;
        [Export] public string DiscountExpr { get; set; } = "";
        /// <summary>
        /// 【NP60·2026-11-17】`DynamicDiscount` 是否**也作用于"付费翻面（现身）"**。
        ///
        /// 卡文出处：XG031「额外费用：每有一个具有［黑眼］或［白眼］图标的敌方角色，
        /// **打出或翻面**谜之崔米拉奎亚所需的费用减少1」——两条支付通道都要减。
        /// 旧卡 JZ033 写的是「**正面**打出朽灭者的所需费用减少2」⇒ 现身路径不该减。
        ///
        /// 缺省 `false` ＝**保持旧行为**（`TryResolveExtraCost` 里 `instance.IsCovert` 直接放行、不减费）；
        /// 只有卡文明确写"或翻面 / 或付费现身"的才设 `true`。改动落在 `TurnManager.TryResolveExtraCost`
        /// 的唯一分支上，不新增第二条减费通道。
        /// </summary>
        [Export] public bool AppliesOnCovert { get; set; } = false;
        /// <summary>打出前分配移除标志，每移除一个再减1；复用激活标志费用的最少1/权威复检。</summary>
        [Export] public CounterCostSpec CounterDiscount { get; set; }

        /// <summary>允许不移除标志，仍按其余费用修正支付。</summary>
        [Export] public bool CounterDiscountOptional { get; set; }

        /// <summary>实际移除标志并记录支付数量，但不以该数量减少普通费用。</summary>
        [Export] public bool CounterCostIsPaymentOnly { get; set; }



        /// <summary>`SacrificeCharacter`：牺牲代价细则（候选＝本方场上正面角色；口径与 P3·K22 同一实现
        /// `EffectEngine.GetSacrificeCandidates`）。空＝按缺省（不可暗藏者、不限地区、可含自身）。</summary>
        [Export] public SacrificeCostSpec Sacrifice { get; set; } = null;

        /// <summary>
        /// 【LC 批B4·2026-11-07】`ConditionalDiscount`：**条件成立才减费**的条件——所选目标须具有的**子类别**
        /// （空串＝不限定 ⇒ 恒减，等价于无条件减费）。LC009 写 `"僧侣"`：
        /// 「若**结附的目标**是**僧侣角色**，则费用减少 2」。
        /// </summary>
        [Export] public string ConditionSubCategory { get; set; } = "";

        /// <summary>`ConditionalDiscount`：条件成立时的**减费量**（正值＝减）。LC009 ＝ 2。</summary>
        [Export] public int DiscountAmount { get; set; } = 0;

        /// <summary>
        /// 【NP06-B·2026-11-15】`ConditionalDiscount` 的**条件种类**（缺省 `None` ＝看 `ConditionSubCategory` 对目标子类别，
        /// 与旧卡行为逐字一致）。`ControlsNamedCharacter` ⇒ 判"控制者操控名为 `ConditionParam` 的角色"（CQ020）。
        /// 条件不成立 ⇒ 减 0、**照样能按全价打出**（本项永远不阻塞打出）。
        /// </summary>
        [Export] public ExtraCostDiscountCondition ConditionKind { get; set; } = ExtraCostDiscountCondition.None;

        /// <summary>`ConditionKind=ControlsNamedCharacter` ⇒ 角色卡名；`=ControlsSubCategoryCharacter` ⇒ 子类别清单（逗号＝并集）。</summary>
        [Export] public string ConditionParam { get; set; } = "";

        /// <summary>
        /// `TapAnySubCategory`：**可被横置的角色须具有的子类别**（LC008 ＝ `"僧侣"`）。
        /// 空串＝不限子类别（缺省）。候选唯一判据＝`TurnManager.GetExtraCostTapCandidates`。
        /// </summary>
        [Export] public string TapSubCategory { get; set; } = "";

        /// <summary>
        /// 【NP75·2026-11-21】`DiscardColored`：要弃掉的手牌**颜色**（`红`/`绿`/`紫`/`黄`，与
        /// `CardColorNames` 同一套中文名）。空串 ⇒ 任何颜色都算（退化成"弃一张手牌"）。
        ///
        /// 判据读**卡面颜色**（`CardInstance.Colors`，含持续改色后的当前值），不读忠诚、不读图标。
        /// </summary>
        [Export] public string DiscardColor { get; set; } = "";

        /// <summary>
        /// 【NP75·2026-11-21】本额外费用**只在从指定来源区打出时**要求支付（空串＝任何来源区都要付）。
        ///
        /// 卡文出处：CQ014 盖罗涅的召令「持续：…你可以**从墓地中打出**盖罗涅的召令，如同其在你手中一样，
        /// 但需要弃一张【红】牌作为额外费用」——从**手牌**正常打出时**不弃**，只有从墓地打出才弃。
        /// 判定读 `instance.CurrentZone`（`墓地`/`封印区`/`资产区`），在 `TryResolveExtraCost` 入口处短路：
        /// 来源区不符 ⇒ 直接返回 true（＝本张牌这次打出没有这条额外费用）。
        /// </summary>
        [Export] public string OnlyWhenSourceZone { get; set; } = "";
    }

    /// <summary>
    /// 【秘社批次·"牌作代价"】**从某区域取 N 张牌作为发动/打出的代价**（用户 2026-09 口径）。
    ///
    /// 与既有两类代价并列、同一实现风格（代价在**入堆叠之前**支付；候选枚举与门禁共用同一实现，UI 不会与服务端分叉）：
    ///   · `SacrificeCostSpec`（K22，牺牲一个**角色**＝死亡）；
    ///   · `CounterCostSpec`（K5，移除卡上的**标志**）；
    ///   · **本类**（把**牌本身**从某区域取走并做一件事）。
    ///
    /// 覆盖：
    ///  · MSJC010 貘组②③："**将一张/两张封印在貘组上的牌置于你的牌库底**"（`FromZone=SealedZone`，
    ///    `HostSelf=true`，`CostAction=MoveToZone{牌库底}`）；
    ///  · MSJC016 颂亡者②："**将你墓地中的七张牌封印在颂亡者上**"（`FromZone=Graveyard`，`HostSelf=true`，
    ///    `CostAction=Seal{自身,自身}`）；
    ///  · MSJC012 爱弗罗德家族①②："**横置三个本方奴仆/吸血鬼角色**"（`FromZone=BoardArea`，
    ///    `Filter="子类别:奴仆"`，`CostAction=Tap`，`UntappedOnly=true`）。
    /// </summary>
    [GlobalClass]
    public partial class CardCostSpec : RefCounted
    {
        /// <summary>取牌区域：`"封印区"`（缺省）/ `"墓地"` / `"手牌"` / `"场上争夺区"`。</summary>
        [Export] public string FromZone { get; set; } = "封印区";

        /// <summary>取牌来源宿主：`true`（缺省）＝**本效果来源卡**（秘社自身）；
        /// `false` ＝ 来源控制者的任意/全部合法卡（如"你墓地中的…"）。</summary>
        [Export] public bool HostSelf { get; set; } = true;

        /// <summary>张数（缺省 1）。"七张"＝7；"两张"＝2；"三个"＝3。</summary>
        [Export] public int Count { get; set; } = 1;

        /// <summary>筛选串（**复用 `DeckSearchFilter` 语法**，`;`=AND、`,`=OR）：
        /// 例 `"子类别:奴仆"` / `"关键字:灵体;类别:角色"` / `"独有"`。空串＝不限。</summary>
        [Export] public string Filter { get; set; } = "";

        /// <summary>是否**必须支付**（缺省 true）。true＝候选不足 N 张时不能发动；
        /// false＝能取多少取多少（当前仅有 true 的用户口径，保留字段以备后续卡）。</summary>
        [Export] public bool Mandatory { get; set; } = true;

        /// <summary>候选是否限定**未横置**（缺省 false）。用于"横置三个本方角色"（不能重复横置同一张）。</summary>
        [Export] public bool UntappedOnly { get; set; } = false;

        /// <summary>
        /// 【2026-11-01·颂亡者②】候选是否**排除本效果的卡目标**（缺省 false）。
        /// 颂亡者②：先选"要正面进场的死域角色"（`Target`），再选"封印的七张"（本代价）——
        /// 那张目标卡**不能**同时被选作封印代价（否则它既要进场、又被封印，自相矛盾）。
        /// 由此"至少墓地 8 张"＝ 7 张封印 + 1 张目标。
        /// </summary>
        [Export] public bool ExcludeTargetCard { get; set; } = false;

        /// <summary>
        /// 对每张选中的牌执行的**代价动作**（普通 `EffectAction`，复用既有动词，禁止新造特例）。
        /// **约定：动作里的"对象"一律写 `"目标"`** —— `PayCardCost` 会把"选中的那张牌"作为 `target` 传入
        /// （写 `"自身"` 会解析成**来源卡**，即"把秘社自己塞进牌库"这种灾难性误动作，实测踩到）。
        ///  · `ActionVerb.Tap{目标}` → 横置（MSJC012 横置三个奴仆/吸血鬼角色）；
        ///  · `ActionVerb.MoveToZone{目标, 牌库底, 正面, 自己}` → 置于**来源控制者**的牌库底（MSJC010②③）；
        ///  · `ActionVerb.Seal{目标, 自身}` → 把**选中的牌**（target）封印在来源卡（source）上
        ///    （MSJC016②。⚠ 旧注释写 `{"自身","自身"}` 是错的：`ResolveSeal` 的 subjectSide="自身"
        ///    走 default 分支 `SealAndReport(source, …)` 会把**来源秘社自己**封印，选中那张根本没动）。
        /// 为空 ⇒ 只"取走"不做动作（当前无卡使用）。
        /// </summary>
        [Export] public EffectAction CostAction { get; set; } = null;

        /// <summary>
        /// 【XQ 批E·2026-11-03】这批代价是**弃掉**（卡文「弃一张手牌：」）——`true` 时 `PayCardCost`
        /// **不执行 `CostAction`**，而是把选中的牌走 `TurnManager.DiscardCards` 这一唯一弃牌出口：
        ///  · 手牌 → 墓地，且**广播 `OnDiscard`**（弃牌时机成立、"遏制X"按张数计）；
        ///  · 代价付不出（选中牌已不在手牌）⇒ 与 `Mandatory` 同款 fail-closed，拒绝发动。
        /// 为什么不复用 `CostAction`：`CostAction` 里的动词都是"取走/横置/封印"，没有"弃"这个语义，
        /// 而"弃"与"置入墓地"在规则上不等价（前者是弃牌行为，后者不是）。
        /// 首用：XQ038 金特·易卜拉欣「行动2，横置，弃一张手牌：…」。
        /// </summary>
        [Export] public bool AsDiscard { get; set; } = false;

        /// <summary>
        /// 【LC 批B2·2026-11-07·LC010 圣公会教堂】候选是否限定**来源卡所在地区**（缺省 false ＝既有行为逐字不变）。
        /// 用途：「行动，横置，**横置一个本地区的本方僧侣角色**：…」——`FromZone="场上争夺区"`
        /// 的缺省候选是"该控制者**全部地区**的卡"，本条卡文写死了"本地区"，必须收窄。
        /// 判定比较 `ZoneDetailId`（来源＝附属结附的地区），与光环的 `AuraLocalZoneOnly` 同一口径。
        /// </summary>
        [Export] public bool LocalZoneOnly { get; set; } = false;

        /// <summary>
        /// 【XQ 批N·2026-11-08·XQ035 白骨仆人】候选是否**排除来源卡自身**（缺省 false ＝既有行为逐字不变）。
        /// 用途：卡文「将你墓地中的**另一张**角色牌封印在本方秘社上」——来源卡此刻**就在同一片墓地**里，
        /// `FromZone="墓地"` 的候选天然会把它自己算进来（把它自己封印掉、再让它自己回场＝自相矛盾）。
        /// 消费点＝`EffectEngine.IsLegalCardCost`（候选收集 `GetCardCostCandidates` 与权威复检**都调它**）
        /// ⇒ 一处收窄，两侧同源。
        /// </summary>
        [Export] public bool ExcludeSource { get; set; } = false;
    }

    /// <summary>
    /// 【秘社批次·静态规则】**秘社在场期间**对符合条件的卡施加一条静止授予（用户 2026-09 口径）。
    ///
    /// 为什么单独建类、不复用光环（`EffectData.IsAura`）：光环的注册与重算入口
    /// （`EffectEngine.ApplyAura` / `ReevaluateAuras`）读的是 `PlayerCardData.EffectDataList`，
    /// 而秘社模板是 `CouncilCardData`（`PlayerTemplate == null`）⇒ 光环机制**结构上覆盖不到秘社**。
    /// 故按 `LeaderRule`/`PathRule` 同款做法建独立规则类，挂在装配层的 `ZoneManager.OnPostMove` 上重算。
    ///
    /// 覆盖：**MSJC012 爱弗罗德家族**"所有印刷费用小于或等于 2 的本方人类角色额外具有奴仆类别"
    /// （`FilterByMaxCost=2` + `FilterBySubCategories={人类}` + `FilterByCategory=角色` → 授予子类别 `奴仆`）。
    /// **来源卡自身不是角色、不入争夺区**，故天然不会授予自己（无需 `ExcludeSource`）。
    /// </summary>
    [GlobalClass]
    public partial class CouncilStaticGrant : Resource
    {
        /// <summary>按卡类别筛选（角色/附属/事务…）。</summary>
        [Export] public bool FilterByCategory { get; set; }
        [Export] public CardCategory TargetCategoryFlag { get; set; }

        /// <summary>按子类别筛选（任一命中即算命中）。</summary>
        [Export] public bool FilterBySubCategories { get; set; }
        [Export] public Array<string> TargetSubCategories { get; set; } = new Array<string>();

        /// <summary>按**印刷费用上限**筛选（"印刷费用小于或等于 2"＝`FilterByMaxCost=true, MaxCost=2`）。</summary>
        [Export] public bool FilterByMaxCost { get; set; }
        [Export] public int MaxCost { get; set; }

        /// <summary>是否**只影响本地区**（缺省 false＝本控制者全部争夺区）。</summary>
        [Export] public bool LocalZoneOnly { get; set; }

        /// <summary>授予的**子类别**（进 `CardInstance.CurrentSubCategories`，**叠加**不替换；印刷类别不变）。</summary>
        [Export] public string GrantSubCategory { get; set; } = "";

        /// <summary>
        /// 【MSWM01·2026-12-01】**该静态授予要等某条激活能力"本局已发动过"之后才生效**（空＝一直生效）。
        ///
        /// 卡文形态：「行动4，横置：**本局游戏中**，所有你拥有的吸血鬼和法师角色牌，额外具有阴魂类别。」
        /// —— 这不是"秘社在场就生效"的常驻授予，而是**发动之后才点亮、且本局不会关掉**的授予；
        /// 用 `ActivateCondition`/`Condition` 都表达不了（前者只管可发动性，后者管触发结算门禁）。
        ///
        /// 判定：`CardInstance.IsGameAbilityLimitReached(RequireAbilityUsed, ...)` 用的是**本局发动计数**
        /// （`MarkAbilityUsedThisGame` 在"发动被接受、代价付清、即将入堆叠"那一刻 +1）⇒
        /// 只要该能力发动过一次，本标志即恒真（与 `MaxUsesPerGame=1` 天然配套）。
        /// 未登记过该 EffectId ⇒ 计数 0 ⇒ 不授予（fail-closed：名字写错不会静默全量授予）。
        /// </summary>
        [Export] public string RequireAbilityUsed { get; set; } = "";
    }

    /// <summary>
    /// 【P3·K3】持续型"**伤害改由本卡承受**"的受保护对象（**用户 2026-09 口径：JC077/JC121 这类卡是持续效果**，
    /// 不是入堆叠的触发、也不是"替代式效应"框架）。
    /// </summary>
    public enum DamageRedirectVictim
    {
        None,                     // 未声明（不启用）
        /// <summary>本卡所在地区内、**本方**（与本卡同控制者）、**非灵体**的角色（JC077 庇佑圣灵
        /// 「每当一个位于本地区，且非灵体的本方角色将受到伤害时，该伤害改为对庇佑圣灵造成」）。</summary>
        FriendlyNonSpiritLocal,
        /// <summary>本卡**所结附的宿主**（JC121 空鸣御守「每当**受此结附的角色**将受到伤害时，
        /// 该伤害改为对空鸣御守造成」）。</summary>
        AttachedHost,
    }

    /// <summary>【P3·K3】持续型伤害重定向声明（见 <see cref="DamageRedirectVictim"/>）。</summary>
    [GlobalClass]
    public partial class DamageRedirectSpec : RefCounted
    {
        /// <summary>受保护对象；`None` ＝ 不启用（fail-closed：不认识就不生效）。</summary>
        [Export] public DamageRedirectVictim Victim { get; set; } = DamageRedirectVictim.None;
    }

    /// <summary>
    /// 【P3·K4】**持续夺控**的受影响对象（JC036 初拥「持续：**你获得受此结附角色的控制权**」）。
    /// 与一次性 `ActionVerb.GainControl`（JC129「直到回合结束」）的区别：本项是**持续效果**——
    /// 来源卡在场且结附期间一直生效，来源离场/解除结附即**归还**。
    /// </summary>
    public enum ControlGainVictim
    {
        None,          // 未声明（不启用；fail-closed：不认识就不生效）
        /// <summary>本卡**所结附的宿主**（JC036：把受结附角色的控制权交给本卡控制者）。</summary>
        AttachedHost,
    }

    /// <summary>【P3·K4】持续控权声明（见 <see cref="ControlGainVictim"/>）。</summary>
    [GlobalClass]
    public partial class ControlGainSpec : RefCounted
    {
        /// <summary>受影响对象；`None` ＝ 不启用。</summary>
        [Export] public ControlGainVictim Victim { get; set; } = ControlGainVictim.None;
    }

    /// <summary>
    /// 【P3·K4】**实例级形态**的目标类别（JC027 花园地精像"成为一个地精角色"、JC028 鲜血奴仆"成为一个…附属"）。
    /// 用户口径 **A32**：形态**只改实例**（`CardCategory` 覆盖），**没有任何效果改变卡的印刷类别**。
    /// </summary>
    public enum FormCategory
    {
        None,                     // 不改类别
        Character,                // 实例类别＝角色（会参与"目标角色"类判定与角色统计）
        Attachment,               // 实例类别＝附属（JC028：**不保留角色类别**）
        CharacterOrAttachment,    // 实例类别＝角色/附属组合（JC027："它仍然是附属"）
    }

    /// <summary>
    /// 【P3·K4】**实例级形态转换声明**（挂在执行转换的那条效果上，由 `ActionVerb.TransformForm` 施加）。
    /// 覆盖项各自可选：类别覆盖 / 卡名覆盖 / 印刷效果失活（改用 `Effects`）/ 印刷图标与防御清零 / 追加子类别。
    /// </summary>
    [GlobalClass]
    public partial class FormChangeSpec : RefCounted
    {
        /// <summary>实例类别覆盖（`None`＝不改；JC027＝`CharacterOrAttachment`，JC028＝`Attachment`）。</summary>
        [Export] public FormCategory Category { get; set; } = FormCategory.None;

        /// <summary>实例卡名覆盖（JC028＝「鲜血」；空＝不改名）。用户口径：目前不影响显示，但**影响卡名判定**。</summary>
        [Export] public string Name { get; set; } = "";

        /// <summary>"**损失了原有的效果**"（JC028）：该卡不再使用模板印刷效果，改用 `Effects` 作为其效果表。</summary>
        [Export] public bool SuppressPrintedEffects { get; set; } = false;

        /// <summary>"**不具有能力图标和防御力**"（JC028）：实例的印刷能力值（含先手值）与防御清零，
        /// 且**属性重算也不会复活**（`ResetToBaseValues` 共同尊重）。</summary>
        [Export] public bool ZeroPrintedStatistics { get; set; } = false;
        /// <summary>非空时，仅当要改变形态的实例具有该子类别才执行。</summary>
        [Export] public string FormSubjectRequiresSubCategory { get; set; } = "";

        /// <summary>形态生效期间**追加**的子类别（JC027＝「地精」）；撤销形态时移除。</summary>
        [Export] public Array<string> AddSubCategories { get; set; } = new Array<string>();

        /// <summary>形态自己的效果表（`SuppressPrintedEffects=true` 时取代模板效果表）。
        /// JC028：「受此结附的角色获得1防御力 和［黑刀］」＝一条 `GrantToHost` 的持续效果。</summary>
        [Export] public Array<EffectData> Effects { get; set; } = new Array<EffectData>();

        /// <summary>
        /// 【2026-09·JC027 用户口径】**形态自带的授予**（能力图标/属性/关键字/子类别）——**幂等**：
        /// 重复施加同一形态**不会叠加**（卡文"成为一个地精角色，且具有［白眼］［黑刀］［黑星］和 1 防御力
        /// 直到回合结束"是一个**状态**，不是可叠加的增益）⇒ 再次发动仍是 1 白眼/1 黑刀/1 势力/1 防御。
        /// 与 `Actions` 里直接写 `Gain` 的区别：那些是"每次结算都累加"的一次性授予，不适用于形态自带属性。
        /// 引擎侧由 `EffectEngine.ApplyFormGrants` 记账（先撤销上一次形态授予，再授予新的），形态到期一并撤销。
        /// </summary>
        [Export] public Array<EffectGrant> Grants { get; set; } = new Array<EffectGrant>();
    }

    /// <summary>
    /// 【P3·K20】**持续型"失去图标"**声明（JC123 饮魂者朱迪「只要…在场，所有具有锁定标记的角色或暗藏者
    /// 失去所有［黑星］和［白星］能力图标」）。与一次性 `ReplaceIcon` 的区别：这是**在场期间持续抑制**、
    /// 来源离场/标志消失即恢复，且受影响集合会随场上变化重算。
    /// </summary>
    [GlobalClass]
    public partial class IconSuppressionSpec : RefCounted
    {
        /// <summary>要"失去"的**能力图标**清单（如 `黑星`/`白星`）：逐条经 `IconToAttribute` 映射到属性，
        /// 抑制量＝该属性的**当前有效贡献**（`势力` 取 `CurrentPower`；`先手势力` 取授予的『先手势力』）。</summary>
        [Export] public Array<string> Icons { get; set; } = new Array<string>();
        /// <summary>受影响对象须带有**其中任一**卡上标志（空＝不限对象）。
        /// 注：卡库里"锁定标记 / 锁定标志"是同一概念的两种写法 → 两种都登记，二者等效。</summary>
        [Export] public Array<string> RequireCounters { get; set; } = new Array<string>();

        /// <summary>
        /// 【XQ 批M·2026-11-04】受影响对象须属于**来源卡控制者**（"所有**本方**角色…"，XQ030 阿瓦隆岛的迷雾）。
        /// 缺省 false ＝ 沿用旧行为（只按 `RequireCounters` 筛，**不限归属**，JC123 正是如此）。
        /// </summary>
        [Export] public bool AllyOnly { get; set; } = false;
    }

    /// <summary>
    /// 【XQ 批M·2026-11-04】**拥有者级类别改写**（XQ015 爱弗罗德庄园）。
    ///
    /// 卡文：「持续：**所有你所拥有**的人类角色牌，其人类类别改为吸血鬼类别。**所有你所拥有**的非人类且
    /// 非吸血鬼角色牌，**额外具有**奴仆类别。（"拥有"是指所有在游戏开始时位于你牌库中的牌）」
    ///
    /// 与 JC036 初拥的 `ContinuousGrants{SubCategory/SubCategoryRemove}` 是**同一语义的两种作用面**：
    ///  · 初拥只改**一张**（它结附的宿主）⇒ 授予落在宿主实例账本上；
    ///  · 本项改**依据 `OwnerId` 的每一张牌，不管它在哪个区域**（用户 2026-11-04 口径："卡不管在哪都受到
    ///    这个效果影响，并且这个效果根据 owner 影响卡"）⇒ 不能逐个实例写账本（牌库里的实例可能还没
    ///    Initialize、离场又会 `ResetToBaseState` 清账），改为**常驻规则 + 读侧改写**：
    ///    `CardInstance.HasSubCategory` / `EffectiveSubCategories` 每次读取时问 `EffectEngine`。
    ///
    /// 判定基准一律用**印刷类别**（`PlayerTemplate.SubCategories`）——
    /// 否则两条规则会互相污染（被改成吸血鬼的人类牌会同时满足"非人类且非吸血鬼"而多拿一个奴仆）。
    /// </summary>
    [GlobalClass]
    public partial class OwnedSubCategoryRuleSpec : RefCounted
    {
        /// <summary>被改写的原类别名（如 `"人类"`）。</summary>
        [Export] public string ReplaceFrom { get; set; } = "";
        /// <summary>改写后的类别名（如 `"吸血鬼"`）。</summary>
        [Export] public string ReplaceTo { get; set; } = "";
        /// <summary>额外赋予的类别名（如 `"奴仆"`）。</summary>
        [Export] public string ExtraSub { get; set; } = "";
        /// <summary>`ExtraSub` 的**排除条件**：印刷类别含其中任一 ⇒ 不赋予（XQ015：非人类**且非吸血鬼**才拿奴仆）。</summary>
        [Export] public Array<string> ExtraExcludeSubs { get; set; } = new Array<string>();
        /// <summary>
        /// 是否只作用于**角色牌**（印刷 `CategoryFlag` 含 `Character`）。XQ015 卡文写「人类**角色牌**」
        /// 「非人类且非吸血鬼**角色牌**」⇒ 只认角色；非角色牌（事务/附属/地区）不受影响。
        /// </summary>
        [Export] public bool CharactersOnly { get; set; } = true;
    }

    /// <summary>
    /// 【XQ 批C2·2026-11-02】**持续型"图标替换"** 的受影响对象（XQ013 焚血之道 / XQ043 具现化）。
    /// 与一次性 `ActionVerb.ReplaceIcon` 的区别：那是一次结算对**单卡**改写；本项是**来源在场期间持续生效**，
    /// 受影响集合随场上变化重算（来源离场/失效即精确还原）。
    /// </summary>
    public enum IconRewriteVictim
    {
        None,                                   // 未声明（不启用）
        /// <summary>**本方**（与来源卡同控制者）的、**指定子类别**的**正面角色**（XQ013：本方吸血鬼角色）。</summary>
        AllyCharactersOfSubCategory,
        /// <summary>**本卡所结附的地区内**、**指定子类别**的**正面角色**（XQ043：具现化地区内的灵体角色）。</summary>
        CharactersInAttachedAreaOfSubCategory,
        /// <summary>
        /// 【P01·2026-11-13】**本卡所结附的地区内**、具有**指定关键字**的**正面角色**
        /// （XQ043 具现化：所结附地区内的**灵体**角色）。
        ///
        /// 与上一项的分工：上一项 `Param` 是**子类别**（`人类`/`吸血鬼`…，判 `HasSubCategory`）；
        /// 本项 `Param` 是**关键字**（`灵体`/`公开`…，判 `HasKeyword`）。
        /// 为什么必须分开：XQ043 卡文的"灵体"是**关键字**（如 XQ041 启迪之梦：子类别只有`梦境`，
        /// 靠常驻授予拿到【灵体】）—— 用子类别筛选会把真灵体全部漏掉，又会误伤恰好叫"灵体"的子类别。
        ///
        /// ⚠ 用 `HasKeyword`（运行期账本）而非 `HasActiveKeyword`：后者会回落到模板固有声明，
        /// 关键字被压制/撤销后仍报真（假绿）。
        /// </summary>
        CharactersInAttachedAreaWithKeyword,
        /// <summary>
        /// 【BH 批4·BH043 蒂亚戈】**本方**（与来源卡同控制者）的、命中「指定颜色 ∪ 指定子类别」并集的**正面角色**
        /// （BH043：「所有本方【黑】角色和罪犯角色」）。
        /// `Param` 格式：`"颜色列表|子类别列表"`（如 `"黑|罪犯"`；左右任一侧非空即可，颜色走 `CardColorNames.MatchesAny`，
        /// 子类别按 `,` 拆并走 `CardInstance.HasSubCategory`；任一侧命中即通过）。
        /// </summary>
        AllyCharactersOfColorOrSubCategory,
    }

    /// <summary>
    /// 【XQ 批C2】**持续型"图标替换"**声明（XQ013「所有本方吸血鬼角色，其能力框内的［黑眼］［黑星］和
    /// ［白眼］［白星］能力图标都替换成［黑刀］」/ XQ043「具现化地区内的灵体角色，［白眼］［白刀］［白星］
    /// 分别替换为［黑眼］［黑刀］［黑星］」）。
    ///
    /// 与 `IconSuppression` 的分工：那个是"抹掉图标"（净减），本项是**改写**（来源图标 → 目标图标，
    /// 数值按图标对应的属性等价转移），复用 `CardInstance` 的 **7e 图标改写层**（`AddIconRewrite`）——
    /// 该层**不写进授予账本**、每次重算从零重建 ⇒ 天然幂等，也不会抵消其它来源的光环授予。
    ///
    /// 一组 spec ＝**一次映射**（多个来源图标 → 同一个目标图标）；同一张卡的多组映射＝多条 spec
    /// （XQ043 的三对三就写三条）。**不要**把"多对多"塞进一条：一条记录只有一个 `DstIcon`。
    /// </summary>
    [GlobalClass]
    public partial class IconRewriteSpec : RefCounted
    {
        /// <summary>要**被替换掉**的能力图标清单（`,` 自然由数组表达；如 `黑眼`/`黑星`/`白眼`/`白星`）。</summary>
        [Export] public Array<string> SrcIcons { get; set; } = new Array<string>();
        /// <summary>替换**成为**的能力图标（如 `黑刀`）。</summary>
        [Export] public string DstIcon { get; set; } = "";
        /// <summary>受影响对象范围（见 <see cref="IconRewriteVictim"/>）。</summary>
        [Export] public IconRewriteVictim Victim { get; set; } = IconRewriteVictim.None;
        /// <summary>子类别名（`Victim` 两个取值都要求它，如 `吸血鬼` / `灵体`）。</summary>
        [Export] public string Param { get; set; } = "";
    }

    /// <summary>【P3·K20】持续型"**失去魔法领域图标**"的受影响对象（JC099 / JC101）。</summary>
    public enum DomainSuppressionVictim
    {
        None,                             // 未声明（不启用）
        /// <summary>**敌方**（与本卡控制者不同）、**其上有牌封印**的**角色**（JC099 徘徊的鬼魂
        /// 「所有其上有牌封印的敌方角色失去魔法领域图标」）。</summary>
        EnemyCharacterWithSealedCards,
        /// <summary>本卡**所结附的宿主**（JC101 直视深渊「受此结附的角色…失去所有魔法领域图标」）。</summary>
        AttachedHost,
    }

    /// <summary>【P3·K20】持续型"失去魔法领域图标"声明。</summary>
    [GlobalClass]
    public partial class DomainSuppressionSpec : RefCounted
    {
        [Export] public DomainSuppressionVictim Victim { get; set; } = DomainSuppressionVictim.None;

        /// <summary>仅复用对象判定供文本能力失活，不改写其魔法领域。</summary>
        [Export] public bool PreserveDomains { get; set; }
    }

    /// <summary>持续效果前提种类。</summary>
    public enum PrereqKind
    {
        None,
        DomainLoyalty,   // 控制者在某区域的某领域忠诚≥ Amount
        SelfUntapped,    // 来源卡自身未横置（JC068：只要阿格斯IV未横置）
        /// <summary>【P3·B】来源卡**所在地区没有敌方角色**（JC016 执行部精锐；暗藏者不算"角色"）。</summary>
        NoEnemyCharacterInArea,
        /// <summary>【P3·B】来源卡**所在地区有指定归属的势力标志**（JC084 街头混混；`Param`=自己/对手，`Amount`=至少几个，缺省 1）。</summary>
        AreaMarkOwner,
        /// <summary>
        /// 【P3·G 扩展】本卡的**结附宿主**属于指定大类（`Param` = `"角色"` / `"秘社"`；无宿主 → 不满足）。
        /// 用途：JC082 索亚之书「选择一项：·借阅＝结附于目标角色（宿主获得［白眼］）／·收藏＝结附于本方秘社」
        /// —— 两种形态的效果按**宿主种类**区分（打出时选的结附目标即"选择的一项"）。
        /// </summary>
        HostKind,
        /// <summary>
        /// 【隐秘对抗·用户 2026-10-31】**控制者的秘社上有 ≥ `Amount` 个指定标志**（`Param`＝标志名，
        /// 缺省「隐秘」；归属恒为控制者自己，卡文写的是"本方秘社"）。
        /// 用途：卡文**前缀位**的 `【隐秘】屏障` / `【暴露】公开` —— 关键词只在秘社有该标志时生效
        /// （用户口径：BH016「【隐秘】屏障」＝只有秘社上有隐秘标志时屏障才有效）。
        /// 判定实现＝`EffectEngine.EvaluatePrereq` → `CouncilMarks.CountFor`。
        /// ⚠ 标志增减由 `CardManager.AddCounter/RemoveCounter` 触发 `ReevaluatePrereqs`，
        /// 因此【隐秘】类关键词会随标志获得/失去自动生效/失效，不需要卡脚本自己刷新。
        /// </summary>
        CouncilMark,
        /// <summary>
        /// 【LC 批B·2026-11-07·LC018】本卡上**结附有 ≥ Amount 个指定子类别的附属**（`Param`＝子类别名，
        /// 留空＝任意附属；`Amount` 缺省 1）。
        /// 用途：LC018 防暴构装体「持续：若其上**结附有武器**，则获得创伤3」——
        /// 与 `ScaleExpr` 的分工：ScaleExpr 是**线性缩放**（N 个武器 ⇒ N 倍），
        /// 本项是**布尔开关**（有武器就给固定值，多个不叠加）。
        /// 判定同 `EffectValueResolver` 的 `计数:结附附属:…`：读 `AttachedCards` ＋ `HasSubCategory`
        /// （含形态/持续改写后的有效类别）。附属增减会触发 `ReevaluatePrereqs`，自动生效/失效。
        /// </summary>
        HasAttachedSub,
        /// <summary>
        /// 【LC 批B2·2026-11-07·LC011】来源卡**所在地区具有指定地区子类别**（`Param`＝子类别名，如 `"黄昏"`）。
        /// 用途：LC011 荒野长老「持续：若荒野长老位于**黄昏地区**，则其获得屏障」。
        /// 判定复用 `AreaManager.AreaHasSubCategory`：**先认地区实例的运行期授予、再读地区卡模板的 `SubCategories`**
        /// （MSLC05 2026-11-08 已补实例段）⇒ `TK002 黄昏界域`「受此结附的地区额外具有黄昏和异界类别」
        /// 这类运行期授予**本前提能看到**（NP37-A 实施后两侧口径已一致）。
        /// </summary>
        AreaHasSubCategory,
        /// <summary>
        /// 【JZ 批B1·2026-11-10·JZ021】本卡**控制者具有【先手标志】**（`Player.IsFirstPlayer`）。
        /// 用途：JZ021 仙子之翼刺青「持续：…若你具有【先手标志】，该角色获得屏障」。
        /// 判定＝`TurnManager.PlayerManagerRef.IsFirstPlayer(card.ControllerId)`；
        /// 先手标志整局固定（`SetFirstPlayer` 在开局写入、不参与恢复），故不需要 ReevaluatePrereqs 之外的刷新。
        /// ⚠ 与 `EvaluateCondition` 的文本谓词「具有先手标志」（秘社 MSJC001 用）**不是同一个入口**：
        ///    那条走条件判定（发动/结算），本项走**持续前提**（`EvaluatePrereq`），两条通道各管一段，别合并。
        /// </summary>
        FirstPlayerMark,
        /// <summary>
        /// 【JZ·2026-11-10·JZ015】本卡**控制者的秘社组织名 == `Param`**（如 `"盛夏王廷"` / `"凛冬王廷"`）。
        /// 用途：JZ015 仙王奥伯龙「持续：**若你的秘社为盛夏王廷**，则你正面打出仙灵牌的费用减少2」。
        /// 判定：取控制者 `CardZone.CouncilZone` 的秘社卡，比对 `CouncilTemplate?.Organization ??
        /// PlayerTemplate?.Organization`（与 `TargetRestriction.Organization` 同源口径）；无秘社 ⇒ 不满足。
        /// ⚠ 换秘社/秘社变身会改变组织名 → 由 `ReevaluatePrereqs` 的全量重算自动跟随（与其它持续前提同款）。
        /// ⚠ 与 `CouncilMark` 的分工：那条数秘社上的**标志**，本项比对**组织名**，两者互不覆盖。
        /// </summary>
        CouncilOrganization,
        /// <summary>
        /// 【JZ·2026-11-10·JZ032】来源卡**所在地区已被毁灭**（该地区上有毁灭标志）。
        /// 用途：JZ032 癫狂的先知「持续：**若位于已毁灭的地区**，则获得［黑星］［黑星］和声望」。
        /// 判定唯一收口＝`AreaManager.IsAreaDestroyed`（与 `EffectData.AreaTargetDestroyedOnly` 同一个判据：
        /// 毁灭标志存在地区卡实例的 `Counters["毁灭标志"]` 上）。来源不在任何地区 ⇒ 不满足。
        /// ⚠ 毁灭标志增减会触发 `ReevaluatePrereqs`（`AreaManager.AddDestroyMark` 之后的重算），
        /// 故"地区被毁灭 → 先知当场获得图标"不需要卡脚本自己刷新。
        /// </summary>
        SelfAreaDestroyed,
        /// <summary>
        /// 【JZ 批C·2026-11-10·JZ048】来源卡**所在地区有其他本方角色**，且其具有 `Param` 指定的子类别。
        /// 用途：JZ048 街头劫匪「持续：**若本地区有其他本方罪犯角色**，则获得［黑星］和+1防御力」。
        /// 判定：来源控制者、同一 `ZoneDetailId`、**排除来源自身**、`TargetKind.Character`（暗藏者不算"角色"）、
        /// `HasSubCategory(Param)`（实例当前有效类别，含运行期授予/形态改写，与目标筛选的
        /// `CurrentSubCategory` 同一口径）。`Param` 空 ⇒ 不限子类别。
        /// ⚠ 与 `NoEnemyCharacterInArea` 的分工：那条判"**敌方**角色存在与否"，本项判"**本方**某类角色"。
        /// ⚠ 触发点：本地区有卡进出/翻面时 `FireMoved` 会对**双方**各跑一次 `ReevaluatePrereqs`，
        ///    故"另一个罪犯进场/离场 → 劫匪当场加/掉"不需要卡脚本自己刷新。
        /// </summary>
        AreaHasOtherFriendlySubCategory,
        /// <summary>结附宿主当前具有 Param 子类别；前缀 ! 表示不具有（如 宿主 / !宿主）。
        /// 无有效正面宿主、空参数均不成立；只在此新 Kind 解析否定，不反转其他前提的失败值。WM075 使用。</summary>
        HostSubCategory,
        /// <summary>操控指定卡名的正面角色。</summary>
        ControlsNamedCharacter,
        /// <summary>
        /// 【CQ-F08·2026-11-30】控制者操控**独有身份为 `Param`** 的正面角色（比 `PlayerCardData.UniqueField`）。
        ///
        /// 与 <see cref="ControlsNamedCharacter"/> 的分工——两者**不可互相替代**：
        ///  · `ControlsNamedCharacter` 比的是**完整卡名**（`CardName`，如「深渊惧影盖罗涅」）；
        ///  · 本项比的是**独有卡名**（`UniqueField`，如「盖罗涅」）——卡文写「名为**盖罗涅**的角色」时，
        ///    牌面全名带前缀（「深渊惧影**盖罗涅**」），按全名等值判定会静默永不命中。
        ///
        /// 为什么不把所有具名判定改成"包含/模糊匹配"：那会让「盖罗涅」误命中「盖罗涅的学徒」这类
        /// 只是名字里含该词组的卡（2026-11-30 核查口径：把能力**明确绑定到真实身份**，不做模糊放宽）。
        /// 只在该卡文确实指"独有身份"时使用本项。
        /// </summary>
        ControlsUniqueCharacter,
        /// <summary>
        /// 【NP37-B·2026-11-15·CQ001】控制者操控 ≥ `Amount`（缺省 1）个**指定子类别**的正面角色，
        /// **不限地区**、**包含来源自身**（"你操控"＝控制者争夺区全域，与 `AreaHasOtherFriendlySubCategory`
        /// 的"本地区 + 排除自身"是两个不同口径，别混用）。
        ///
        /// `Param`＝子类别清单（逗号分隔＝**并集**，如 `"机械,魔像"`）；空 ⇒ **不成立并告警**（fail-closed）。
        /// 用途：CQ001「若你操控人工智能角色 → 屏障」「若你操控机械或魔像角色 → 机动」。
        /// 判定复用 `ControlsNamedCharacter` 的集合枚举与"是否算角色"判据（正面、非暗藏、未死亡、
        /// 类别含 `Character`），只把"卡名相等"换成"子类别命中"。
        /// </summary>
        ControlsSubCategoryCharacter,
        /// <summary>本地区有敌方角色或暗藏者具有任一指定标志（逗号 OR）；创伤读取 Trauma。</summary>
        LocalEnemyHasMarker,
        GraveyardAtLeast,
        LocalAreaHasAttachmentSubCategory,
        /// <summary>
        /// 【JZ015·2026-11-27】本卡**控制者秘社的当前牌名 == `Param`**（如 `"盛夏王廷"` / `"凛冬王廷"`）。
        ///
        /// 与 <see cref="CouncilOrganization"/> 的分工——两者**不可互相替代**：
        ///  · `CouncilOrganization` 比的是秘社卡数据里的 **`Organization`**（组织名，`MSJZ02`／`ZHMSJZ02` 都是「仙灵」）；
        ///  · 本项比的是**当前有效面的 `CardName`**（牌名，盛夏面「盛夏王廷」、凛冬面「凛冬王廷」）。
        ///
        /// 为什么必须分开（2026-11-27 反馈核查）：JZ015 卡文写的是「若你的秘社为**盛夏王廷**」——那是牌名。
        /// 旧声明把它喂给了 `CouncilOrganization`，两面对比的组织名都是「仙灵」⇒ 永不命中、**静默失效**
        /// （持续减费不生效、死亡抓牌不触发），旧用例还把这个错误入口断言成了"正确契约"。
        ///
        /// 判定读 `CouncilMarks.HasCouncilNamed`（遍历全部秘社、取当前有效模板的 `CardName`），
        /// 所以秘社转面后自动跟随：盛夏面 ⇒「盛夏王廷」命中，转成凛冬面 ⇒ 自动改为「凛冬王廷」命中、
        /// 盛夏那条随 `ReevaluatePrereqs` 全量重算撤销减费。
        /// </summary>
        CouncilName,
        /// <summary>
        /// 【WM 十问·D09/D14·2026-11-28】来源卡**所在地区存在一张具有 `Param` 子类别的牌**
        /// （任意阵营；争夺区＋该地区上的附属都算）。
        ///
        /// 用途：WM050 高文·卡尔森／WM068 幽明生「持续：若位于黄昏地区，**或本地区有梦境**，
        /// 或其上封印有卡牌，…」——「本地区有梦境」＝本地区有「梦境」子类别的**牌**，
        /// 而不是"地区卡本身有梦境子类别"（那是 <see cref="AreaHasSubCategory"/>，判的是地区模板/授予）。
        ///
        /// 判定：`ZoneManager.GetZoneCards(AreaZone/AttachedZone, 0, card.ZoneDetailId)`（0＝不限控制者）
        /// ＋ `CardInstance.HasSubCategory(Param)`（含运行期授予/形态改写后的有效类别），排除 `IsDying`。
        /// `Param` 空或来源不在任何地区 ⇒ 不满足（fail-closed）。
        /// ⚠ 卡文没有写「本方」⇒ **不限阵营**；这与 `AreaHasOtherFriendlySubCategory`（本方＋排除自身）不同。
        /// ⚠ 卡进出该地区会触发 `FireMoved` → `ReevaluatePrereqs`，前提自动成立/失效。
        /// </summary>
        LocalAreaHasSubCategoryCard,
        /// <summary>
        /// 【WM 十问·D09/D14·2026-11-28】来源卡**其上封印有 ≥ `Amount`（缺省 1）张卡牌**。
        ///
        /// 用途：WM050／WM068「…**或其上封印有卡牌**…」；同族既有表达是 `PrereqSpec.MirrorSealedIcons`
        /// （按封印牌**镜像图标**）与 `ScaleExpr="计数:封印牌:自身"`（按张数缩放），
        /// 本项是第三种：**布尔开关**（有牌就成立，几张不叠加）。
        ///
        /// 判定＝`CardInstance.SealedCards.Count >= max(1, Amount)`（与图标镜像、计数表达式同一字段）。
        /// ⚠ 封印/解封都经 `ZoneManager.MoveToSealedZone` / `FireMoved` → 自动重算，卡脚本无需自己刷新。
        /// </summary>
        SelfHasSealedCards,
        /// <summary>
        /// 【WM 十问·D04·2026-11-28】来源卡**其上有指示物标志**（`Param` 空＝任意标志，非空＝该标志）。
        ///
        /// 用途：WM029 被胁迫的政要「持续：**若其上有指示物标志**，被胁迫的政要获得声望」——
        /// 条件主语与授予落点**都是来源卡自己**，故不需要"逐卡求值"通道，普通 `PrereqSpec` 即可。
        /// （旧声明把这条挂在"缺逐卡求值通道"上，属误判：卡文的"其"指本卡，不是别的目标。）
        ///
        /// 判定与 `TargetRestriction.HasCounter` 的 `Param="*"` **同一口径**：
        /// 遍历 `Counters` 取任一 `> 0`（`Param` 非空时只看指定名、阈值 `Amount`，缺省 1）。
        /// ⚠ 与 `SelfHasSealedCards` 的分工：那条判"其上封印着别的牌"（`SealedCards`），本项判"卡上有标志"。
        /// ⚠ `CardManager.AddCounter/RemoveCounter` 会触发 `ReevaluatePrereqs(该卡控制者)` ⇒ 放/移标志即时生效。
        /// </summary>
        SelfHasAnyCounter,
        /// <summary>
        /// 【WM014-1·2026-11-30】本卡**控制者的当前分数低于对手**（`PlayerManager.GetScoreTotal` 比较）。
        /// 卡文出处：WM014 执行部特遣组「…**或本方分数少于敌方**，则…」——这条与
        /// `CouncilName` 一起放进 `AnyOf`（或组合），不能写成 `Condition`：持续授予的门禁只认 `PrereqSpec`。
        /// 分数来自计分区实时求和（与胜负检查同一份），故分数变动后由 `ReevaluatePrereqs` 自动跟随。
        /// </summary>
        ScoreBelowOpponent,
        /// <summary>
        /// 【BQ 批3·BQ096/BQ097】本方秘社上封印有 ≥ `Amount`（缺省 1）张牌。
        /// 封印落地（`TurnManager.SealCard`）与解封/离封印区（`ZoneManager.FireMoved`/`DetachSealedCards`）
        /// 均调用 `ReevaluatePrereqs`，故持续授予随封印牌数量跨过阈值自动施加/撤销。
        /// </summary>
        CouncilSealedAtLeast,
        OwnCoreInSourceArea,
        OwnCoreInPlay,
    }

    /// <summary>目标选择的规模模式（【K2】群体/批量动作）。</summary>
    public enum MassMode
    {
        /// <summary>单目标（缺省，`TargetSpec` 的既有语义不变）。</summary>
        Single,
        /// <summary>
        /// 群体：作用于"某地区内符合条件的所有卡"，**不需要玩家选单个目标**。
        /// 地区 = 本次结算的目标地区（`targetAreaId`，如打出时选的地区/触发事件所在地），为空时＝来源所在地区；
        /// 集合条件 = `TargetSpec` 的 `Kind` / `IncludeCovert` / `Filter`（检索筛选语法）/ `Restrictions`。
        /// 执行方式：一次结算内对集合每张卡各执行一次动作（**不做"批量期间挂起触发"**，见 `MassTargetPool`）。
        /// </summary>
        AllInArea,
    }

    // ==================== 数据节点 ====================

    /// <summary>目标选择描述（D16 目标校验层使用）。
    /// 继承 RefCounted：见 EffectAction 说明（引用计数，避免 GC 误回收）。</summary>
    [GlobalClass]
    public partial class TargetSpec : RefCounted, Script.Data.Effects.ITargetDesc
    {
        /// <summary>目标种类（复用 TargetKind）。</summary>
        [Export] public TargetKind Kind { get; set; } = TargetKind.None;

        /// <summary>
        /// 【K14·或种类】第二个可接受的大类（`None` = 无）。与 <see cref="Kind"/> 构成 **OR**（单目标二选一），
        /// 用于卡文"目标**附属或资产**"这类表达（JC107）；`Restrictions`/`Filter` 等条件对两个大类同样适用。
        /// 取候选时两个大类的候选池合并；结算复检接受任一。
        /// </summary>
        [Export] public TargetKind KindAlt { get; set; } = TargetKind.None;

        /// <summary>显式以 DeckSearchFilter 结构语法筛选场上对象；缺省保留旧自然语言路径。</summary>
        [Export] public bool StructuredFilter { get; set; } = false;

        /// <summary>目标过滤条件文本（如"已横置""具魔法领域图标""结附于角色"）。</summary>
        [Export] public string Filter { get; set; } = "";

        /// <summary>是否需要玩家选择目标。JC011（横置所有敌方角色）等不需取对象时为 false。</summary>
        [Export] public bool NeedsSelection { get; set; } = true;

        /// <summary>
        /// 【XQ029·2026-11-11】目标**可选**（卡文"然后你**可以**…"）。
        ///
        /// 语义（与 `EffectAction.Optional` 的区别很重要）：
        ///  · `EffectAction.Optional`＝**动作**可选（结算时问玩家"要不要做这一步"）；
        ///  · 本标志＝**目标**可选（**发动门禁**允许"一个合法候选都没有"时照样发动）。
        ///
        /// 三个消费点（缺一就会出现"按钮亮着点了被拒"或"墓地空了整条能力发不动"）：
        ///  ① `ActivateEligibility.CheckActivateCore`：无合法目标不再拒绝发动（否则 XQ029 在空墓地时
        ///     连"获得黑眼与声望"那半条也发不动——正是用户报的缺陷）；
        ///  ② `EffectEngine.ActivateAbility` 第 2.5 步：`target == null` 不再判"缺少目标"；
        ///  ③ 结算：依赖"目标"的动作因目标为空而 `MarkActionIneffective` ⇒ 由 `ThenDependent` 阻断后续从属段，
        ///     其余不依赖目标的动作（Gain/Draw…）照常执行（既有机制，无需新代码）。
        ///
        /// **不**放宽"有候选却选了非法目标"的校验：给了目标就必须合法（`TargetValidity.Check` 照常）。
        /// </summary>
        [Export] public bool Optional { get; set; } = false;

        /// <summary>没有合法目标时仍可入堆叠。有候选时必须照常指定。</summary>
        [Export] public bool MayOmitTargetWhenEmpty { get; set; } = false;
        public bool AllowsEmptyTarget => Optional || MayOmitTargetWhenEmpty;

        /// <summary>是否允许以来源自身（施法者）为目标。默认 false（触发效果一般不能打自己）。
        /// "袭击"类关键词（KeywordEffects.Strike）设为 true：巨型蝙蝠现身袭击可指定自身为目标。
        /// 注意：GetLocalZoneTargets 在收集候选时据此决定是否排除 t.Source。</summary>
        [Export] public bool CanTargetSelf { get; set; } = false;

        /// <summary>
        /// 【2026-09·JC052 用户口径】群体/集合动作里"排除来源卡自身"的**版本敏感**写法：
        /// 卡文的"消灭所有本地区的**其他**角色和暗藏者"里的"其他"＝**与收集该效果时同一张卡**。
        /// 若来源卡在此期间**版本号已变**（如进场触发 A 收集后本卡翻面／重新现身），
        /// 现存的这张"自己"对老效果而言**已不是同一张卡** ⇒ 应当**纳入集合（可被消灭）**。
        ///
        /// 语义（`MassTargetPool.Collect` 消费）：
        ///  · `CanTargetSelf = true` → 本标志无意义（本就不排除自身）；
        ///  · `VersionSkipsSelf = false`（缺省）→ 一律排除来源自身（既有行为，绝大多数"其他角色"效果）；
        ///  · `VersionSkipsSelf = true` → **仅当**"来源卡版本号 == 收集该效果时的版本号"才排除；
        ///    版本号未知（如打出/激活路径未记录）时保守排除（与缺省一致）。
        /// 用途：JC052 终焉的诗寇蒂「进场触发：消灭所有本地区的其他角色和暗藏者」。
        /// </summary>
        [Export] public bool VersionSkipsSelf { get; set; } = false;

        /// <summary>
        /// 【2026-09·JC048 用户口径】**"一条效果、动作按顺序执行"模式**：
        /// `true` 时 `ResolveEffect` **不**按"整条动作序列对每个群体目标各跑一遍"执行，而是
        /// **动作按声明顺序**依次执行：普通动作只执行一次；声明了 `EffectAction.MassInArea` 的动作
        /// 对该群体集合各执行一次；声明了 `EffectAction.RequirePredicate` 的动作在条件不满足时跳过。
        /// 缺省 `false` ＝维持既有群体语义（JC050/JC052/JC011 等不变）。
        /// </summary>
        [Export] public bool MassSequential { get; set; } = false;

        /// <summary>
        /// 【P3·复合目标限制】第二条**完整**目标声明，与本体构成 **OR**（卡文"目标**……或……**"且两侧条件不同时用，
        /// 如 JC043「消灭目标**结附于秘社**或**本地区**上的附属」——两者都是附属，但一靠宿主种类、
        /// 一靠"本地区"，无法用 `KindAlt`（只表达大类 OR）或 `Restrictions`（AND）表达）。
        /// 语义：候选池＝两条各自收集的并集（去重，本体优先）；合法性/结算复检＝任一条通过即通过。
        /// 为空（缺省）时行为与既有实现完全一致。
        /// </summary>
        [Export] public TargetSpec SpecAlt { get; set; } = null;

        /// <summary>是否限定"本地区"：目标须与来源同 AREASLOT（规则⑥）。默认 false。</summary>
        [Export] public bool IsLocalZone { get; set; } = false;

        /// <summary>目标须位于来源的相邻地区；结算使用发动时的来源地区。</summary>
        [Export] public bool AdjacentToSourceArea { get; set; }

        /// <summary>
        /// 【P3】目标候选**跨全部地区**（显式 opt-in）：触发路径默认只取"来源所在 SLOT"内的候选
        /// （本地区语义），来源**没有地区**（如结附于秘社的附属、秘社自身）或卡文本身未限定本地区时，
        /// 用本标志显式打开"全场争夺区"候选。
        /// 用途：JC009 远东六号科研所（结附于本方秘社）「进场触发：将目标角色封印在本卡上，然后遏制1」——
        /// 卡文/FAQ 只要求"选择一个角色"，不限定地区。
        /// </summary>
        [Export] public bool AllAreas { get; set; } = false;
        [Export] public bool AreaMustBeDestroyed { get; set; }

        /// <summary>
        /// 【XQ 批C·2026-10-31】目标候选**排除本卡当前的结附宿主**（卡文「结附在**另一个**目标角色上」，
        /// XQ047 防弹战术背心）。仅对"来源卡是已结附的附属"有意义：
        /// `source.AttachedTo` 为 null（未结附/结附地区）时本开关不产生任何过滤。
        ///
        /// 为什么不是 `CanTargetSelf`：`CanTargetSelf` 排的是**来源卡自身**，而这里要排的是
        /// **宿主角色**（另一张卡）；对附属卡"重结附到同一宿主"是合法但**毫无收益**的操作，
        /// 放出来只会让玩家白付费用。
        ///
        /// 消费点：`TurnManager.AppendAreaZoneCandidates`（取候选）+ `TargetValidity.CheckOne`（结算复检）。
        /// 群体集合 `MassTargetPool` **不支持**本开关（它拿不到来源卡实例）——群体类卡文不会写"另一个宿主"。
        /// </summary>
        [Export] public bool ExcludeAttachHost { get; set; } = false;

        /// <summary>是否同时接受"暗藏者"作为合法目标（与 Kind=Character 组合表达"角色或暗藏者"）。
        /// 设 true 时 Character 校验允许 IsCovert 任一状态（角色/暗藏者均合法）。
        /// 注（2026-08-11）：翻面（规则③）改由**版本号**覆盖——SetCovert 触发 BumpVersion，
        /// 结算时 IsTargetLost 比对 TargetVersionId 不一致即判丢失（正→反、反→正双向皆丢）。
        /// 本标志只放宽"入栈/结算时"的静态朝向合法性，不影响翻面丢失。</summary>
        [Export] public bool IncludeCovert { get; set; } = false;

        /// <summary>精筛条件列表（全部满足才通过）。含 LocalZone 等数据驱动限定，由 TargetValidity.Check 统一校验。
        /// 注（2026-08-11）：原 ControllerChangedToEnemy/Friendly、SubCategoryGained/Lost 等"结算前变化"类枚举已删除，
        /// 其语义改由 D16 版本号方案统一覆盖（控制者/子类别变化触发 BumpVersion，结算比对 TargetVersionId 判丢失），
        /// 不再经 Restrictions 声明方向性记忆。</summary>
        [Export] public Godot.Collections.Array<TargetRestriction> Restrictions { get; set; }
            = new Godot.Collections.Array<TargetRestriction>();

        /// <summary>条件参数（子类型名/卡名/数值等，配合带参 Restrictions 使用，如 CostAtLeast 的门槛值）。</summary>
        [Export] public string Param { get; set; } = "";

        /// <summary>
        /// 【K2】群体规模模式（缺省 `Single`＝既有单目标语义）。
        /// 设 `AllInArea` 时本效果作用于"地区内符合条件的所有卡"（见 `MassMode` 与 `MassTargetPool`）：
        /// 动作序列会对集合内每张卡各执行一次，**在一次结算内全部完成**；`NeedsSelection` 应为 false。
        /// </summary>
        [Export] public MassMode MassMode { get; set; } = MassMode.Single;

        /// <summary>
        /// 【秘社批次·卡上标志门槛】目标（或群体集合成员）**其上某标志的数量须 ≥ N**。
        /// 写法 `<标志名>:<N>`（如 MSJC013 计时者②「消灭**所有其上有三个或更多时间标志**的角色和附属」
        /// ＝ `"时间标志:3"`）；空串＝不限。
        /// 消费点：`MassTargetPool.MatchesOne`（群体集合）与 `CardManager.GetLocalZoneTargets` / `HasLegalTarget`
        /// （单目标候选）；单一解析实现在 `MassTargetPool.MeetsMinCounters`。
        /// </summary>
        [Export] public string MinCounters { get; set; } = "";

    }

    /// <summary>
    /// 【K15·多目标槽位】一个"目标槽"：除了"该槽接受什么目标"（复用 `TargetSpec` 的全部字段）外，
    /// 额外表达"这个槽是否可以留空"。
    /// 语义（用户 2026-09 口径）：卡文"选择目标本方角色**和/或**目标敌方角色"＝两个槽（本方角色 / 敌方角色），
    /// **各自可留空**（`Optional=true`），但整条效果**至少要有 `MinChosenSlots` 个槽被填**
    /// （JC021＝1：一个都不选就不算合法打出）。
    /// </summary>
    [GlobalClass]
    public partial class TargetSlot : RefCounted
    {
        /// <summary>该槽接受的目标描述（`Kind` / `KindAlt` / `Filter` / `Restrictions` / `IsLocalZone`…）。</summary>
        [Export] public TargetSpec Spec { get; set; } = new TargetSpec();

        /// <summary>该槽是否可留空（true＝玩家可以不选这个槽；false＝必须选一个合法目标）。</summary>
        [Export] public bool Optional { get; set; } = true;

        /// <summary>选择窗口里的槽位提示（如"本方角色""敌方角色""目标地区"）。</summary>
        [Export] public string Label { get; set; } = "";

        /// <summary>
        /// 【2026-10 用户口径·JC092】选择窗口里的**动作提示**（一句话说明"选中该槽后会怎样"，
        /// 如"将你墓地中的角色牌以暗藏者状态置于该地区"）。
        /// 用途：场上点选/地区选择的提示语**由数据给出、不再由 UI 猜**（原先硬编码"将移动至该地区"
        /// ⇒ JC092 的"选择地区"槽显示成了移动提示，与卡文不符）。
        /// 空＝UI 用中性兜底文案（"请点击一个高亮的地区。"）。
        /// </summary>
        [Export] public string Hint { get; set; } = "";

        /// <summary>
        /// 【K15·槽间依赖】本槽候选是否**排除"位于本效果已选中的『地区槽』内的卡"**
        /// （用户 2026-09 口径：JC021 的 FAQ 禁止原地移动 → 已经在该目的地的角色**不出现在候选里**）。
        /// 因此取目标顺序上，"地区槽"应先于标记了本标志的卡槽被选择。
        /// </summary>
        [Export] public bool ExcludeInChosenArea { get; set; } = false;

        /// <summary>已经选择了地区槽时，本槽只接受该地区的卡。</summary>
        [Export] public bool SameAsChosenArea { get; set; }

        /// <summary>
        /// 【2026-11-01·批次五 用户口径·哨兵②】**该槽只作"参照"，不作为动作主体**。
        ///
        /// 卡文："选择目标本方角色，将其移动到**目标**具有锁定标志的角色或暗藏者所在的地区" ——
        /// 第二个"目标"只是**目的地锚点**，被移动的只有第一个目标。
        /// 默认 `false`＝该槽的卡是"被作用的角色"，动作序列对它各跑一遍（JC021"将这些角色移动到…"）；
        /// `true`＝结算时**跳过**对它执行动作序列（`MultiTargetSlots.ChosenExecCardUids` 会滤掉它），
        /// 但仍参与合法性校验、仍按槽序写进 `StackEntry.TargetCardUids`（供"目标丢失"判定与日志追溯）。
        /// </summary>
        [Export] public bool ReferenceOnly { get; set; } = false;

        /// <summary>此槽只接受结算来源自己封印的牌。</summary>
        [Export] public bool SealedOnSource { get; set; }

        /// <summary>
        /// 【XQ 批L·2026-11-04】**槽间依赖：本槽候选须与"指定槽已选的卡"属于同一控制者**。
        ///
        /// 卡文出处：XQ020 灵魂通道「将目标角色或附属上的所有指示物标志，移动到**另一个由相同玩家操控的**
        /// 目标角色或附属上」——第二槽的候选范围由第一槽的选择**动态收窄**，不是固定的"本方/敌方"筛选
        /// （`TargetRestriction.Friendly` 只能按"相对来源的方向"筛，表达不了"与上一槽同一玩家"）。
        ///
        /// 语义：`-1`（缺省）＝无依赖，行为与既有完全一致；
        ///        `n ≥ 0` ⇒ 取候选/复检时读第 n 槽已选中的卡，只保留 `ControllerId` 相同者；
        ///        第 n 槽**尚未选**（或它根本不是卡槽）⇒ 本槽**无候选**（fail-closed，绝不放开成"全部"）。
        ///        因此取目标顺序上，被依赖的槽必须排在前面（`TargetSlots` 数组顺序即选择顺序）。
        /// </summary>
        [Export] public int SameControllerAsSlot { get; set; } = -1;

        /// <summary>
        /// 【批K·2026-11-17】**槽间依赖：本槽候选须与"指定槽已选的卡"位于同一地区**。
        ///
        /// 卡文出处：WM017 砰！「选择一个本方角色，该角色对**本地区**的另一个目标角色造成 X 点伤害」——
        /// 事务卡自身没有所属地区，句子的"本地区"锚在**被选中的那个角色**身上；改用
        /// `TargetSpec.IsLocalZone` 会去读来源卡的 `ZoneDetailId`（事务卡为空）⇒ 判不出来。
        ///
        /// 语义：`-1`（缺省）＝无依赖，行为与既有完全一致；
        ///        `n ≥ 0` ⇒ 取候选/复检时读**下标 n**（0-based，与 `TargetSlots` 数组下标一致，
        ///        与 `SameControllerAsSlot` 同款）的槽已选中的卡，只保留 `ZoneDetailId` 与它相同者；
        ///        第 n 槽**尚未选**或它不在地图上的任何地区 ⇒ 本槽**无候选**（fail-closed，绝不放开成"全部"）。
        ///        被依赖的槽必须排在前面（`TargetSlots` 数组顺序即选择顺序）。
        /// </summary>
        [Export] public int SameAreaAsSlot { get; set; } = -1;
    }

    /// <summary>
    /// 【K16·模式分支】一个"模式"（卡文"选择一项：·… ·…"）：自带目标声明与动作序列。
    /// 口径（用户 2026-09）：模式**在打出时选定、付费之前**，选定后**入堆叠即不可更改**；
    /// 结算时只执行所选模式的目标/动作（另一模式完全不参与）。
    /// </summary>
    [GlobalClass]
    public partial class EffectMode : RefCounted
    {
        /// <summary>模式名（选择窗口的按钮文本，如"将目标角色潜伏"）。</summary>
        [Export] public string Label { get; set; } = "";

        /// <summary>
        /// 【2026-11·堆叠区精确卡文】**该分支**对应的卡文小段（可选，空＝未填）。
        /// 卡面 `PlayerCardData.Effects` 是"一段全文、可能含多个效果/多个分支"的字符串，
        /// 程序无法可靠按索引切出"选中分支"；故由作者在 `Build` 里把每个 `·分支` 的文本单独填入本字段。
        /// 堆叠区显示时：`EffectData.Modes[StackEntry.ModeIndex].CardText` 优先于整条 `EffectData.CardText`。
        /// </summary>
        [Export] public string CardText { get; set; } = "";

        /// <summary>缺省继承父能力目标。显式声明 `Kind=None` 表示该模式不取目标。</summary>
        [Export] public TargetSpec Target { get; set; }

        /// <summary>该模式的动作序列。</summary>
        [Export] public Array<EffectAction> Actions { get; set; } = new Array<EffectAction>();

        /// <summary>
        /// 【WM084·2026-12-01】**该选项"此刻对这个玩家是否可做"的前提**（空＝不判）。
        ///
        /// 只在 `EffectData.EachPlayerItems`（"每位玩家选择一项或多项"）通道里被消费：
        /// 前提不成立的选项**不向该玩家提问**（例如"牺牲一个附属"而他没有附属、
        /// "移除两个本方势力标志"而他只有 1 个）——否则玩家会被问一个做了也没效果的空选项，
        /// 而"选了却什么都没发生"在规则上是不允许的（选项必须真的执行）。
        ///
        /// 语义与 `EffectCondition.Predicate` 同一套实现（`EffectEngine.EvaluateCondition`），
        /// 求值时以**被询问的那个玩家**为效果控制者（`effectController`）。
        /// </summary>
        [Export] public string RequirePredicate { get; set; } = "";

        /// <summary>【WM084】`RequirePredicate` 的参数（与 `EffectCondition.Param` 同款）。</summary>
        [Export] public string RequireParam { get; set; } = "";

        /// <summary>
        /// 【NP02-E·2026-11-21】**该选项的子效果**（可空）。
        ///
        /// 非空时本选项的"目标 + 动作"**完全由它承载**（`Target`/`Actions` 不再参与）：
        /// 子效果可以声明 `TargetSlots`（多槽，含地区槽 ＋ 卡槽）、`SequentialSlots`
        /// 以及既有的一整套"逐槽选择 / 逐动作跳过"语义。
        ///
        /// 为什么需要它：`EffectMode.Target` 是**单个** `TargetSpec`，表达不了
        /// 「选目标地区 ＋ 你墓地中的目标角色牌」这类**两个锁定目标**的分支
        /// （CQ028②；同一形态的先例是 JC092 用 `TargetSlots` 双槽写的）。
        /// 旧卡不填本字段 ⇒ 一行不用改，仍走 `Target`/`Actions`。
        /// </summary>
        [Export] public EffectData Effect { get; set; } = null;
    }

    /// <summary>
    /// 【P3】持续性**玩家级费用修正**的声明（见 `EffectData.ContinuousCostMod`）。
    /// 卡文形态："持续：每个回合中你所打出的第一张**装备牌**，其所需费用减少1"（JC026）。
    /// </summary>
    [GlobalClass]
    public partial class ContinuousCostModSpec : RefCounted
    {
        /// <summary>非空时实时求值持续减费，仅支持 PerTurn=false；旧定值登记路径不变。</summary>
        [Export] public string AmountExpr { get; set; } = "";

        /// <summary>额外要求被打出的牌具有来源选择的领域。仅用在动态费用修正。</summary>
        [Export] public bool RequireRememberedMagicDomain { get; set; }

        /// <summary>只减来源控制者在本局登记的核心角色实例。</summary>
        [Export] public bool RequireFriendlyCoreCharacter { get; set; }

        public bool IsDynamic => RequireRememberedMagicDomain || RequireFriendlyCoreCharacter || !string.IsNullOrEmpty(AmountExpr);

        /// <summary>修正值：**正值＝减费**（与 `Gain{"费用减少",N}` 同一约定：`实际费用 = 印刷费用 - mod`），如 1。</summary>
        [Export] public int Amount { get; set; } = 1;

        /// <summary>限定条件（`CostModFilter` 语法，如 `子类别:装备` / `组织:王座会`；空＝全匹配）。</summary>
        [Export] public string Filter { get; set; } = "";

        /// <summary>
        /// 该减免作用于哪条**付费通道**：
        ///  · `"打出"`（缺省）＝ 打出手牌卡的费用（`PlayCard` / 秘密派遣）；
        ///  · `"现身"`＝ **暗藏者付费翻面（现身）**的费用（`TurnManager.RevealCovert`；JC033「所有本方暗藏者，
        ///    付费翻面时其所需费用减少1」）。
        /// 两条通道各自查询、互不串台。
        /// </summary>
        [Export] public string CostScope { get; set; } = "打出";

        /// <summary>
        /// `true` ＝"**每回合可再生的一次性**"：本回合用掉后失效、**下回合自动恢复**（直到来源卡离场）；
        /// `false` ＝整回合持续生效（不限张数）。
        /// </summary>
        [Export] public bool PerTurn { get; set; } = true;

        /// <summary>合格打出或付费现身即消耗一次，免费打出也适用。</summary>
        [Export] public bool ConsumeOnMatchingPlay { get; set; }

        /// <summary>
        /// 【R01·2026-11-30】`true` ＝这条费用修正**只服务被报价的这张卡自己**（卡文写的是
        /// 「…<本卡卡名>的所需费用就减少N」，如 WM024「阿剌穆特杀手的所需费用就减少2」）。
        ///
        /// 为什么必须显式标：`DynamicCostModification` 的第二段是"扫场上其它来源"，
        /// 而 `ActiveDeclarations()` 会把**手牌里的同名副本**也算成来源（`Scope=HandOrArea` 在手牌时命中生效区），
        /// 于是同方手里另有一张同名卡、或场上另有一张同名正面角色时，本卡的减费会被**重复叠加**。
        ///
        /// 缺省 `false` ＝ 保持旧语义（作用于其它牌，如 WM025「所有本方吸血鬼角色的现身费用减少X」）。
        /// 消费点＝`EffectEngine.DynamicCostModification`：标 true 的声明**只在"被报价卡＝来源卡"时**计入。
        /// </summary>
        [Export] public bool SelfOnly { get; set; }
    }

    /// <summary>
    /// 【CQ029·2026-11-21 用户裁定】持续性**忠诚替代许可**（见 `EffectData.LoyaltySubstitution`）。
    ///
    /// 卡文形态（CQ029 妖僧拉斯普京③）：「持续：你所打出或付费现身的**独有角色牌**，
    /// 可以用【绿】、【红】或【紫】来**替代任意种类忠诚需求**。」
    ///
    /// 用户 2026-11-21 裁定＝**1:1 点数替代**（不是"资产区有该色就放行"）：
    ///  · 需求 `<颜色>N` 的判据改为"该色自身点数 ＋ **替代源剩余点数** ≥ N"；
    ///  · **一个替代点只能抵一个需求点**，用掉就没有了；
    ///  · 抵扣顺序固定为"每种需求先用自己的本色顶"，剩下的缺口才吃替代池
    ///    （这是唯一能同时满足"1:1"与"多色需求不重复计数"的算法）；
    ///  · 用户原话的例子：需求【黄】3、资产区＝绿1＋红1＋紫1 ⇒ 缺口 3、替代池 3 ⇒ **通过**。
    ///
    /// ⚠ 与 `EffectData.ContinuousCostMod` 同款：本声明**只在来源卡处于生效区且前提满足时**才被查询
    /// （`EffectEngine.GetLoyaltySubstitutions`）；来源离场/失去前提即自动失效，不需要撤销通道。
    /// ⚠ 只作用于**费用/忠诚校验期**（`PlayerManager.CanPayLoyalty`），不改资产区点数、不改卡面需求。
    /// </summary>
    [GlobalClass]
    public partial class LoyaltySubstitutionSpec : RefCounted
    {
        /// <summary>
        /// 替代源颜色（`;` 分隔，如 `"绿;红;紫"`）。空串 ⇒ 本声明**不成立**（fail-closed，
        /// 不许退化成"无条件放行"）。解析走全库唯一映射 `CardColorNames`。
        /// </summary>
        [Export] public string SourceColors { get; set; } = "";

        /// <summary>
        /// 可被替代的需求种类：`颜色` / `领域` / `全部`（缺省 `全部`）。
        /// CQ029 的 FAQ 明确「可以代替**魔法领域图标**的忠诚需求」⇒ 写 `全部`。
        /// 取值写错 ⇒ fail-closed（当作不可替代），不退化成"随便放行"。
        /// </summary>
        [Export] public string AppliesTo { get; set; } = "全部";

        /// <summary>限定"独有牌"（`PlayerCardData.UniqueField` 非空）。CQ029＝true（"独有角色牌"）。</summary>
        [Export] public bool RequireUnique { get; set; } = false;

        /// <summary>限定卡类别（`None`＝不限）。CQ029＝`Character`（"独有**角色**牌"）。</summary>
        [Export] public CardCategory RequireCategory { get; set; } = CardCategory.None;

        /// <summary>
        /// 适用通道（`,` 分隔）：`打出` / `现身`。缺省两条都适用
        /// （CQ029 卡文「你所**打出或付费现身**的独有角色牌」）。
        /// </summary>
        [Export] public string Channels { get; set; } = "打出,现身";
    }

    /// <summary>
    /// 【P3·一次性待触发承诺（"本回合中，当你…下一次…时，你可以…"）】
    /// 一个"承诺"：声明"在指定的**触发时机**首次出现时，兑现一组动作"，并可在**到期点**（现支持"本回合结束"）
    /// 自动作废。用于 JC082 索亚之书「快速行动2，横置：**本回合中**，当你赢得**下一次**调查对抗时，
    /// 你可以抓一张牌」——效果本身不立即做事，而是**登记**这份承诺。
    ///
    /// 语义（与卡文一一对应）：
    ///  · 登记：`EffectData.Pending` 非空的激活/触发效果**结算时**由 `EffectEngine` 登记到承诺表；
    ///  · 兑现：相应时机首次出现且**归属该玩家**时，承诺被**兑现一次**（走正常触发管线：入堆叠→排序→让过→结算），
    ///    并立即从承诺表移除（"**下一次**"＝只兑现一次，与玩家最终是否选择执行无关）；
    ///  · 到期：`Expire="本回合结束"` → 回合结束时（`ExpireTurnEndEffects`）作废未兑现的承诺；
    ///  · 可选性：`Optional=true`（卡文"你可以"）→ 兑现时作为**非强制**触发（玩家可在排序窗放弃）。
    /// </summary>
    [GlobalClass]
    public partial class PendingEffectSpec : RefCounted
    {
        /// <summary>兑现时机（哪个触发时机首次出现时兑现）。</summary>
        [Export] public EffectTiming Timing { get; set; } = EffectTiming.OnInvestigationWon;

        /// <summary>到期点。目前只支持 `"本回合结束"`（空＝不过期，需显式兑现）。</summary>
        [Export] public string Expire { get; set; } = "本回合结束";

        /// <summary>是否可选（卡文"你可以"→ true：兑现时作为非强制触发，玩家可放弃）。</summary>
        [Export] public bool Optional { get; set; } = true;

        /// <summary>兑现时执行的动作序列。</summary>
        [Export] public Array<EffectAction> Actions { get; set; } = new Array<EffectAction>();
    }

    /// <summary>
    /// 单条持续授予（B组专用，持续效果"赋予什么"的结构化表达）。
    /// 继承 RefCounted：见 EffectAction 说明（引用计数，避免 GC 误回收）。</summary>
    [GlobalClass]
    public partial class EffectGrant : RefCounted
    {
        /// <summary>授予种类：Keyword（关键字，如"公开""先手""调查"）/ Icon（图标，如"心心""白眼""黑刀"）/ Attribute（标志属性计数，如"战斗属性"）。</summary>
        [Export] public string Kind { get; set; } = "Keyword";
        /// <summary>授予的值（关键字名/图标名/属性名）。</summary>
        [Export] public string Value { get; set; } = "";
        /// <summary>数量（主要用于 Attribute 叠加计数，默认 1）。</summary>
        [Export] public int Amount { get; set; } = 1;
    }

    /// <summary>
    /// 通用效果节点（B/C/F 三组共用）。
    /// 字段按用途分组：
    ///  - 调度元信息：EffectId / Timing / PlayTiming / ActivateWindow / ActivateCondition / Cost / Forced
    ///  - 持续专用：   Scope / ContinuousPrereq / ContinuousEffect
    ///  - 结算要素：   Target / Condition / Actions / Duration
    ///  - 备注：       FaqNote
    ///
    /// 继承 RefCounted：本项目的所有具体效果均由卡片 C# 脚本在构造函数中构建并挂入
    /// EffectDataList，不序列化进 .tres（.tres 仅保存牌面基础信息），故无需 Resource 派生；
    /// 但 RefCounted 提供引用计数，避免 GodotObject 在 GC 时被误回收导致 EffectDataList 元素失效。
    /// </summary>
    [GlobalClass]
    public partial class EffectData : RefCounted
    {
        /// <summary>目标丢失时仍执行明确独立的动作；丢失对象以 null 传给动作。</summary>
        [Export] public bool ContinueWithoutLostTarget { get; set; } = false;
        /// <summary>独立地区目标丢失时保留其余动作，丢失的地区以空值传给结算。</summary>
        [Export] public bool ContinueWithoutLostAreaTarget { get; set; } = false;
        /// <summary>打出前可选择不取地区；已选地区仍须遵守原目标规则。</summary>
        [Export] public bool OptionalPlayAreaTarget { get; set; } = false;
        // ---- 调度元信息 ----
        [Export] public string EffectId { get; set; }
        /// <summary>历史匿名能力补齐 ID 时，用于导出同一声明的原指纹。</summary>
        [System.ComponentModel.DefaultValue(-1)] public int FormerAnonymousOrdinal { get; set; } = -1;
        [Export] public EffectTiming Timing { get; set; }
        /// <summary>秘社开局效果在初始地区全部就位后、双方调度前结算。</summary>
        [Export] public bool ResolveBeforeMulligan { get; set; }
        [Export] public PlayTiming PlayTiming { get; set; } = PlayTiming.MainPhase; // 仅事务卡用
        /// <summary>本张牌在堆叠中时禁止响应；与快速打出时机正交。旧 NonResponsive 声明仍兼容。</summary>
        [Export] public bool CannotBeRespondedTo { get; set; }
        /// <summary>本持续效果生效时，正常打出或付费现身本方核心的卡条目不能被响应。</summary>
        [Export] public bool FriendlyCoreEntryCannotBeRespondedTo { get; set; }
        [Export] public string ActivateWindow { get; set; } = "";   // 快速行动/行动/触发（角色·附属激活）
        /// <summary>
        /// 【K26·阶段排除】本效果**不可发动 / 不可（作为该卡效果）打出**的阶段名（多个用 `,` 分隔，空=无排除）。
        /// 已登记的阶段名（与用户规则文本一致）：
        ///  · `"分配战斗伤害阶段"` = `TurnPhase.CombatStrength`（战斗对抗结算中由败方分配伤害的那一步）。
        /// 事务卡用法：卡上任一 `OnSorceryCast` 效果声明排除 → 该卡在该阶段不可打出（`TurnManager.PlayCard` 门禁）。
        /// 激活能力用法：该激活效果在该阶段不可发动（`ActivateEligibility` 高亮/候选 + `EffectEngine.ActivateAbility` 权威门禁）。
        /// 单一判定实现见 `PhaseGateRule`；未登记的阶段名按"不排除"处理并告警（防拼错静默失效）。
        /// </summary>
        [Export] public string ExcludedPhases { get; set; } = "";
        /// <summary>
        /// 【2026-09·JC117】**只允许在指定阶段发动**（多个用 `,` 分隔，空=不限制）——与 `ExcludedPhases` 互补的白名单。
        /// 已登记的阶段名（`PhaseGateRule` 统一判定）：
        ///  · `"行动阶段"` = `TurnPhase.ActionFirst | ActionSecond`（先手/后手行动步骤）；
        ///  · `"对抗阶段"` = `PreCombat | CombatInvestigation | CombatStrength | CombatPower`。
        /// **只作用于"发动/激活"**（`ActivateEligibility` 高亮/候选 + `EffectEngine.ActivateAbility` 权威门禁）；
        /// **不作用于卡牌打出**——打出侧的"只能在行动阶段打出"用 `PlayerCardData.LimitToActionPhaseOnly`
        /// （两者不要混用，避免同一句卡文有两份实现）。
        /// 未登记的阶段名按"不满足"处理（⇒ 该效果不可发动）并告警一次（防拼错静默放开）。
        /// </summary>
        [Export] public string OnlyPhases { get; set; } = "";
        [Export] public string ActivateCondition { get; set; } = ""; // 发动许可（横置本角色+快速行动2…）

        /// <summary>在支付激活代价前锁定结附宿主的 UID 和版本。</summary>
        [Export] public bool LockAttachHostBeforeCost { get; set; } = false;
        /// <summary>
        /// 【NP76·2026-11-21·CQ015②】`ActivateCondition` 里"**将本卡移回拥有者手中**"这一代价的**对象**。
        ///
        /// 为什么需要单独一格：CQ015 元屠、阿鼻双剑把它自己（附属）作为代价移回手牌，
        /// 而这条能力是**授予给宿主**的——激活时 `source` ＝ **宿主**，
        /// "本卡"若按 `source` 解析会把**宿主**移回手牌（灾难性错人）。
        ///
        /// 取值：空串（缺省）＝ `source` 自身（旧行为，无卡使用）；`"授予源"`＝**授予这条能力的那张卡**
        /// （经 `EffectEngine` 的运行期授予账本反查，`EffectData.GrantedAbility` 的源）。
        /// 只对 `GrantedAbility` 授予来的能力有意义；卡面固有能力的 `"授予源"` 无源可查 ⇒ fail-closed 不发动。
        /// </summary>
        [Export] public string ActivateCostSubject { get; set; } = "";
        [Export] public int Cost { get; set; } = 0;                 // 费用数字（快速行动N 中的 N）

        /// <summary>
        /// 【LC 秘社批2·2026-11-08·MSLC03 洛杉矶警察局】「支付 N【名誉点】**或** M」这类
        /// **二选一费用**里的名誉点分支数量（0＝没有这个分支，旧行为逐字不变）。
        ///
        /// 语义：发动时**先试名誉点**——秘社上有 ≥ `RenownAltCost` 点 ⇒ 扣名誉点、`Cost` 不再扣；
        /// 不够 ⇒ 退回普通费用 `Cost`（连带正常的花费校验）。
        /// 「优先名誉点」是本项目对"或"的既定取法（名誉点不可回收、费用每回合恢复，先花更稀缺的那种），
        /// 与卡文"或"不冲突：两条路都是合法支付方式，只差玩家手动挑选。
        ///
        /// 消费点**两处必须同源**（否则会出现"按钮亮着、点了被拒"）：
        ///  · 门禁 `ActivateEligibility` 判「名誉点够 **或** 费用够」；
        ///  · 实扣 `EffectEngine.ActivateAbility` 付完后再 `SpendRenown`。
        /// </summary>
        [Export] public int RenownAltCost { get; set; } = 0;

        /// <summary>发动时必须支付的名誉点，可与普通费用同时存在。</summary>
        [Export] public int RenownCost { get; set; } = 0;

        /// <summary>发动时选择一个已指定本方角色的待结算堆叠条目。</summary>
        [Export] public bool TargetPendingEntryAimingAtFriendlyCharacter { get; set; }

        /// <summary>
        /// 【2026-10 用户口径·JC108】**该激活能力的发动方式＝双击**（用户："可以把效果改为双击激活效果选择目标"）：
        /// true ⇒ 不进"拖到目标上"的手势（`ActivateEligibility.CanDragActivate` 返回 false）——
        /// 因为本效果的目标**含自身**（`CanTargetSelf=true`），而拖拽把"落点＝来源卡自身"表达成**取消**
        /// （用户实测："拖拽后在这张卡自己身上松开会识别为取消效果"）。
        /// 走双击时链路：`CardUI` 收到双击 → `Arena.OnAttachmentDoubleClicked` → `OpenAttachmentActivateChoice`
        /// → 目标选择窗（场上高亮 + 点击，**含自身**）→ 发动。**默认 false**：既有
        /// "恰好 1 条能力 + 需选场上卡目标 ⇒ 拖拽"的手势完全不变。
        /// </summary>
        [Export] public bool ActivateByDoubleClick { get; set; } = false;
        /// <summary>
        /// 【K23·次数上限】本能力**每回合最多发动次数**（0 = 不限次；卡文"该能力每回合只能发动一次/两次"）。
        /// 用户 2026-09 口径：
        ///  · 计数基准 = **每张卡 · 每回合 · 每能力**（按 `EffectId` 分别计数，见 `CardInstance.GetAbilityUsesThisTurn`）；
        ///  · **该卡版本号变动 ⇒ 限制重新可用**（`CardInstance.BumpVersion` 会清空该卡的计数）；
        ///  · 回合重置发生在**重置步骤**（`TurnManager.DoReset` → `CardManager.ResetAllAbilityUsesThisTurn`）。
        /// 消费点（两处，避免重复计数）：激活 = `ActivateEligibility` 门禁 + `EffectEngine.ActivateAbility` 登记；
        /// 触发 = `TurnManager.ResolveEntry` 的 Trigger 分支（结算前检查并登记）。
        /// </summary>
        [Export] public int MaxUsesPerTurn { get; set; } = 0;
        /// <summary>触发的每回合次数在成功入栈时用掉，结算不重复检查或登记。</summary>
        [Export] public bool CountTriggerUseOnPush { get; set; }

        /// <summary>两个发动座位各有独立的实例回合次数。</summary>
        [Export] public bool MaxUsesPerTurnPerActivator { get; set; }

        public string TurnUseKey(int playerId)
            => MaxUsesPerTurnPerActivator ? $"{EffectId}@P{playerId}" : EffectId;

        /// <summary>本地区附属上的玩家势力标志计入本地区赢取阈值。</summary>
        [Export] public bool AttachedPowerCountsForAreaWin { get; set; }
        /// <summary>
        /// 【A57·次数上限·每局游戏】本能力**每局游戏最多发动次数**（0 = 不限次；
        /// 卡文"该能力**每局游戏只能发动一次**"，如秘社 MSJC001『帷幕守望』行动4）。
        /// 与 K23 `MaxUsesPerTurn` 平行，差别只在**重置时机**：
        ///  · 计数基准 = **每张卡 · 每局 · 每能力**（按 `EffectId` 分别计数，见 `CardInstance.GetAbilityUsesThisGame`）；
        ///  · **不随回合重置**（重置步骤只清 `MaxUsesPerTurn` 的计数）；
        ///  · **不因离场/换区/回手/版本号变动清零**（`ResetToBaseState`/`BumpVersion` 只清回合计数）——
        ///    "每局一次"是整局维度的承诺，不能靠换区刷回来；
        ///  · 只有**重开一局**才恢复（实例按局重建；另在开局处显式 `CardManager.ResetAllAbilityUsesThisGame()` 兜底）。
        /// 消费点与 K23 完全一致（激活 = `ActivateEligibility` 门禁 + `EffectEngine.ActivateAbility` 登记；
        /// 触发 = `TurnManager.ResolveEntry` 的 Trigger 分支），避免出现第二条判定。
        /// </summary>
        [Export] public int MaxUsesPerGame { get; set; } = 0;

        /// <summary>
        /// 【NP71·2026-11-19 用户裁定】**同名共享**：同一个「玩家＋卡名＋本效果」每回合只**生效**一次。
        ///
        /// 用户原话："全部可触发，按实例各算各的，加一个和威名类似的锁，同名角色发动一样的效果只会生效一次。"
        ///
        /// 与 `MaxUsesPerTurn` 的分工（**两条都要**，缺一不可）：
        ///  · `MaxUsesPerTurn` 按**实例**计次 ⇒ 三张同名角色**都能各自触发**（"全部可触发，按实例各算各的"）；
        ///  · `SameNameOncePerTurn` 按**卡名**去重 ⇒ 第一张真的产生效果，后两张的结算被跳过（"只会生效一次"）。
        ///
        /// 与【威名】的去重（`PlacementDedupTags`）同思路但**窗口不同**：威名是"一次广播内"，这里是"一整个回合"。
        /// 实现：`EffectEngine.ResolveEffectCore` 入口按 `控制者|卡名|EffectId` 记回合号（`NowTurn`），
        /// 命中同回合即跳过——因此**触发照常收集、次数照常消费**，只是动作不执行。
        /// ⚠ 只对**同名**成立；不同卡名的同名效果各自生效。
        /// </summary>
        [Export] public bool SameNameOncePerTurn { get; set; } = false;

        /// <summary>
        /// 【CQ010-2·2026-11-19】**整段动作序列重复几次**（卡文"…每有一个X，就**重复一次该过程**"）。
        ///
        /// 取值走 `EffectValueResolver`（与 `ValueExpr` 同一份求值器、同一套上下文），
        /// 例：`计数:秘社标志:隐秘:自己`＝本方秘社上每个【隐秘】各重复一次。
        ///
        /// 语义：`Actions` **原样再执行 N 遍**（N＝表达式值），即总共执行 1+N 遍。
        ///  · 求值失败 / ≤0 ⇒ **不重复**（只执行原本那一遍）并打日志 —— 与 `ValueExpr` 的
        ///    "X=0 ⇒ 整条不发动"不同：这里 0 是合法业务值（没有【隐秘】就是不做第二次）。
        ///  · 只在**普通动作链**上生效（`ExecuteActions` 那一条路）。群体/多目标/顺序群体通道
        ///    声明了本字段会打告警并**不展开** —— 那些通道的"重复"语义歧义（重复整段？还是对每个目标重复？），
        ///    不做猜测；真需要时另立原语。
        ///  · 展开方式是**把动作列表复制成 1+N 份**再交给既有执行器，因此挂起-续算（`PendingChain`）
        ///    与动作级条件（`RequirePredicate`）、`$X` 替换全部照常生效，执行器一行不改。
        /// </summary>
        [Export] public string RepeatExpr { get; set; } = "";
        [Export] public bool RepeatOptional { get; set; }

        // 展示牌的「隐秘」段属于可放弃的对抗后触发。
        private bool _forced;
        [Export] public bool Forced
        {
            get => Timing != EffectTiming.OnSecretDuelEnded && _forced;
            set => _forced = value;
        }

        /// <summary>
        /// 【传闻·2026-11-09 用户口径】**只在这张卡"从哪些区"进入墓地时才算触发**（`"手牌,牌库"` 这种逗号清单；空＝不限）。
        ///
        /// 为什么需要：触发时机 `OnEnterGraveyard` 是"任何形式进墓地都发"，而传闻的定义是
        /// 「带传闻的卡**被从手牌或牌库**置入墓地时触发」——触发那一刻它必然已在墓地，
        /// 单看 `CurrentZone` 永远成立，区分不了"从手牌/牌库丢的"与"本来就是别的区进来的"。
        /// 判据取 `TriggerContext.PreviousZone`（发点 `ZoneManager.MoveToGraveyard` 带上来）。
        ///
        /// 只在**收集阶段**判定（`TriggerRegistry`），不参与结算复检（卡已经在墓地，不会中途换区导致重判）。
        /// 缺省空 ⇒ 全库其余触发逐字不变。
        /// </summary>
        [Export] public string EnterGraveyardFromZones { get; set; } = "";

        /// <summary>只收集因宿主闪烁而进入墓地的事件；原因在入墓广播时快照，普通潜伏/消灭不算。缺省 false 不限。</summary>
        [Export] public bool EnterGraveyardByHostFlickerOnly { get; set; } = false;

        /// <summary>
        /// 【WM006④·2026-11-17】只收集**非抓牌步骤**的抓牌事件（`Timing = OnDraw` 专用）。
        ///
        /// 卡文依据：WM006④「当对手**在非抓牌步骤**抓牌时，若本方秘社上没有【暴露】，你可以抓等量的牌」。
        /// 判据＝`TriggerContext.IsDrawStepDraw`（由 `TurnManager` 在 `OnDraw` 广播那一刻按
        /// `CurrentPhase == TurnPhase.StartDraw` 快照下来）——**不在收集期回读 `CurrentPhase`**：
        /// 抓牌步骤里的效果抓牌、响应窗口内的续算，回读都会得到"已经不是步骤了"的错误事实。
        ///
        /// 只在**收集阶段**过滤（与 `EnterGraveyardByHostFlickerOnly` 同款），不参与结算复检。
        /// 缺省 false ⇒ 全库其余 `OnDraw` 触发逐字不变。
        /// </summary>
        [Export] public bool NotInDrawStepOnly { get; set; } = false;

        /// <summary>
        /// 【传闻·2026-11-09】这条模板是"**卡面固有**关键词的触发形态"：卡面写了该关键词就生效，
        /// 不需要卡脚本再写一条同名 `EffectData`（`KeywordEffects._triggerTemplates` 里的模板据此决定收集通道）。
        /// </summary>
        [Export] public bool CollectOnInherentKeyword { get; set; } = false;
        /// <summary>
        /// 【K1·动态数值 X】本效果的动态值表达式（空 = 无动态值）。动作参数里用占位符 `$X` 引用（见 `EffectAction.Args`）。
        /// 已登记写法见 `EffectValueResolver`（`事件数量` / `计数:区域:…` / `计数:卡上标志:…` / `计数:地区标志:…` / `玩家选择`）。
        /// **X 求值为 0 时该效果不算发动**（用户 2026-09 口径）：触发不收集、激活不可发动、结算直接跳过；
        /// 表达式未登记或依赖未实现（如"玩家选择"缺数值输入 UI）同样按"不发动"处理（fail-closed）。
        /// </summary>
        [Export] public string ValueExpr { get; set; } = "";

        /// <summary>
        /// 【2026-09·JC048 用户口径】"X 在**结算时**求值，不要用收集时的值卡'是否发动'"：
        /// `false`（缺省）→ 维持既有口径（K1/A39：`X=0` 的**数量型**效果**不算发动**，收集阶段即跳过）；
        /// `true` → **跳过收集阶段的 X=0 门禁**，X 留到结算时求值（结算时若仍为 0，则自然什么也不做）。
        ///
        /// 用途：JC048 诅咒沙漏②「该地区每有一个时间标志就对地区内所有角色造成 1 点伤害」——
        /// 它与①「在诅咒沙漏上放一个时间标志」是**两条同时间的效果**：收集发生在**放标志之前**，
        /// 于是首个准备步骤收集时 X=0 被整条跳过 ⇒ 表现成"**只有牺牲那一回合才造成伤害**"
        /// （用户实测："JC048 效果给自己放置标记，每次放置都要造成伤害，不是只有 JC048 牺牲的时候造成伤害"）。
        /// </summary>
        [Export] public bool ValueAtResolve { get; set; } = false;
        [Export] public CovertTriggerMode TriggerCovertMode { get; set; } = CovertTriggerMode.FaceUp; // 触发对暗藏状态的要求（默认仅正面朝上可触发）
        /// <summary>结算前校验【来源卡版本号】是否未变（默认 false）。设 true 时，入栈时记录来源卡 VersionId，
        /// 结算时若来源卡 VersionId 已变（离场/翻面/进手牌/进墓地等触发 BumpVersion），则跳过结算。
        /// 争夺区→争夺区移动不 BumpVersion，故不影响此类效果结算。机动（Maneuver）等依赖来源卡身份稳定的效果设 true。</summary>
        [Export] public bool RequireSourceVersionUnchanged { get; set; } = false;

        /// <summary>
        /// 【XQ 批K·2026-11-04】这条激活能力**双方玩家都能发动**（卡文「…**双方玩家都能够发动此能力**」，XQ022）。
        ///
        /// 缺省 `false` ＝ 只有**控制者**能发动（旧行为，全库其余激活能力逐字不变）。
        ///
        /// 语义与落点（三处配套，缺一即"看着能发动其实不行"）：
        ///  · 候选枚举 `ActivateEligibility.GetEligibleAbilities`：原本在**遍历卡**之前就 `ControllerId != playerId → continue`，
        ///    本标志为真时改成**逐效果**判定（同一张卡上其余能力仍只归控制者）；
        ///  · 权威门禁 `EffectEngine.ActivateAbility`：优先权/行动窗口/费用**一律按"发动者"**判
        ///    （发动者＝当前优先权玩家），而不是来源卡控制者；
        ///  · 发动代价由**发动者**付（不是控制者付）——卡文写"双方玩家都能够发动"，那么谁按下去谁掏钱。
        ///
        /// ⚠ 目标筛选里凡是"本方/敌方"口径的，仍按**来源卡控制者**判（那是卡文对卡的描述，不随发动者变）。
        /// </summary>
        [Export] public bool ActivatableByBothSides { get; set; } = false;

        /// <summary>
        /// 【WM 批B·2026-11-09】**条件式**双向发动：仅当"**非控制者**那一方想发动"时才检查的前提。
        ///
        /// 卡文出处：
        ///  · WM057 信息掮客「行动2，横置：进行一次隐秘对抗。**若敌方秘社上有【隐秘】，则敌方玩家也可以发动本能力**」；
        ///  · WM063 黑市「持续：**若敌方秘社上有【隐秘】，则敌方玩家也可以发动黑市的能力**」。
        ///
        /// 与 `ActivatableByBothSides` 的分工：后者是**无条件**双方可发动（XQ022），本字段是**有前提**的双方可发动。
        /// 口径：控制者自己发动**不看**本前提（卡文限制的是"敌方玩家"），只有对手发动时才判。
        ///
        /// 写法：`<类别>:<参数>:<数量>`，目前只登记一种——
        ///  · `秘社标志:隐秘:1` ⇒ **发动者自己**的秘社上有 ≥1 个【隐秘】（"敌方秘社"是站在控制者视角说的，
        ///    对发动者而言就是"本方秘社"，故计数对象＝发动者）。
        /// 空串（缺省）＝不检查（旧行为逐字不变）。未登记的类别 **fail-closed**（不可发动 + 报错），
        /// 不许把拼错当成"前提恒成立"。
        /// </summary>
        [Export] public string BothSidesPrereq { get; set; } = "";

        // ---- 持续专用（B组） ----
        // 默认 Specified：由 IsEffectActiveInZone 走 GetDefaultScope（附属→AttachTarget，角色→AreaZone），
        // 实现"附属默认在附属区生效、角色默认在争夺区生效"。此前默认 AreaZone 会让未声明 Scope 的
        // 附属卡激活效果被误当角色区判定而失效（D46）。显式声明 Scope 的效果按声明。
        [Export] public ZoneScope Scope { get; set; } = ZoneScope.Specified;
        [Export] public string ContinuousPrereq { get; set; } = "常驻"; // 持续前提（常驻/心灵领域忠诚≥2…），兼容旧文本
        [Export] public ContinuousPrereqSpec PrereqSpec { get; set; } = null; // 结构化前提（D19-②，优先于文本）
        [Export] public string ContinuousEffect { get; set; } = "";      // 持续效果文本（获得图标/关键字…）
        [Export] public Array<EffectGrant> ContinuousGrants { get; set; } = new Array<EffectGrant>(); // 持续授予结构化（关键字/图标/属性）

        // ---- 【隐秘对抗·2026-10-31】"在进行隐秘对抗时，你所展示的某类牌获得 +N"（持续型，8 张） ----
        // 卡文形态＝「持续：在进行隐秘对抗时，你所展示的{筛选}牌获得+N」（BQ038/BQ113/WM021/WM076/XG048 等）。
        // 与"**本次**隐秘对抗中…"（写在 `ActionVerb.SecretDuel` 的动作参数里）**不是一回事**：
        //  · 持续型：只要本效果生效（卡在场/前提成立）就一直在，**每次**隐秘对抗都加；
        //  · 本次型：只对该条效果发起的那一次对抗生效（见 `EffectAction` 里 SecretDuel 的 `加成|归属|筛选|数值`）。
        // 作用对象＝**该效果控制者**自己展示的牌（卡文恒写"你所展示的"），不影响对手。
        // 判定口径与 `DeckSearchFilter` 完全一致（`派系:红` / `领域:星空` / `子类别:吸血鬼` / `组织:国家机构`…），
        // 空串＝任意展示牌。**未提供加成时 `SecretDuelShownBonus` 保持 0**，不会进任何求和。
        [Export] public int SecretDuelShownBonus { get; set; } = 0;
        [Export] public string SecretDuelShownBonusFilter { get; set; } = "";
        /// <summary>
        /// 加成的动态值（`EffectValueResolver` 语法；非空时**优先于** `SecretDuelShownBonus`）。
        /// 用于"获得 +X"（BQ001 脑叶专家：X＝封印在本方秘社上名为精神锚点之卡牌的数量）。
        /// </summary>
        [Export] public string SecretDuelShownBonusExpr { get; set; } = "";

        /// <summary>
        /// 【BH 批3·BH020 计划：避世密约】当来源秘密计划处于**背面朝上**（`SecretPlanRule.IsFaceDown`）时，
        /// 本持续效果**不生效**（如「在秘密计划状态下此能力不生效」）。缺省 `false`（普通秘密计划背面仍照常生效）。
        /// </summary>
        [Export] public bool DisableWhenPlanFaceDown { get; set; } = false;

        /// <summary>
        /// 【WM079③·2026-11-30】"若任一地区上有名为无知路人的本方角色，张角**参与该地区的势力对抗**"。
        ///
        /// 语义：本卡**不在**那个地区，但按卡文它的势力值要**计进那个地区**的势力对抗。
        /// 值＝`DeckSearchFilter` 筛选串（如 `名称:无知路人;类别:角色`）：该地区存在**同控制者的正面角色**
        /// 命中该筛选时，本卡的势力值（`AreaStatsCalculator.ValueOf(Power)`）加进该地区该玩家的势力合计。
        /// 生效条件：`Timing = Continuous`、来源卡在**争夺区**（未横置、正面）、且效果在来源区生效。
        /// 消费点＝`EffectEngine.CrossAreaPowerContribution`（被 `AreaStatsCalculator` 的
        /// `SumPlayerValue(Power)` 与 `GetAreaStats` 调用）；本卡已在目标地区时**不重复计**。
        /// </summary>
        [Export] public string CrossAreaPowerFilter { get; set; } = "";

        /// <summary>
        /// 【WM095·2026-11-30】"持续：所有**你拥有**的梦境、梦魇和幽灵牌获得【传闻】"。
        ///
        /// 值＝**子类别清单**（`,` 分隔，本卡＝`梦境,梦魇,幽灵`）；空＝不声明。
        /// "你拥有的"＝`card.OwnerId == 来源卡.EffectiveControllerId`（按**拥有**判，不按控制者——
        /// 被对手夺控的己方牌仍是"你拥有的牌"）。
        /// 跨区生效：手牌 / 牌库 / 墓地 / 场上都算（卡文没限定区）。
        /// 生命周期与其它持续声明同款（`Timing = Continuous`，来源离场/被压制/前提丧失即自动失效）。
        /// 消费点＝`EffectEngine.HasGrantedLegend`，被**传闻的单一判定**
        /// `FamousKeywordRule.HasEffectiveFamous` 与 `TriggerRegistry` 的关键词收集通道共用
        /// ⇒ "被授予的传闻"既能触发自己的传闻能力，也能被 WM098 枯井的"传闻牌"筛选命中（同一个查询）。
        /// </summary>
        [Export] public string GrantLegendToOwnedSubCategories { get; set; } = "";

        /// <summary>
        /// 【WM094-2/3·2026-11-30】"每当一个暗藏者现身时，除非其操控者为**每个在其上的锁定标志**支付 1，
        /// 否则**终止**之"。值＝标志名（`"锁定标志"`；空＝该效果不提供此费用）。
        ///
        /// 语义＝**替换式费用**（不是触发窗口）：暗藏者付费现身时，若本效果生效，则现身的总费用
        /// ＝印刷费用（减费后）＋ 该暗藏者身上本标志的数量 × 1；**付不起 ⇒ 现身被终止**（卡留在原处）。
        /// 因此卡面的「强制」不需要 `Forced`：玩家没有"不付也能翻"的选项，只有"付得起/付不起"两种结果。
        /// 消费点＝`TurnManager.RevealCovert`（`EffectEngine.RevealTaxFor`）；多个来源各自相加。
        /// </summary>
        [Export] public string RevealTaxCounter { get; set; } = "";

        /// <summary>持续能力：敌方正面在场角色实际重置前，其控制者须支付的费用。</summary>
        [Export] public int EnemyCharacterResetTax { get; set; }

        /// <summary>持续能力：按最后一层生效顺序倍乘来源卡的七类图标。0 或 1 不产生修正。</summary>
        [Export] public int FinalIconMultiplier { get; set; }

        /// <summary>
        /// 【WM098-2·2026-11-30】"每当敌方玩家从手中弃掉一张传闻卡牌，或有传闻卡牌从敌方牌库置入墓地时，
        /// 其传闻能力不能发动，**改为将该牌封印在枯井上**"。true＝本效果生效期间，敌方牌从**手牌/牌库**
        /// 进墓地时**不真的进墓地**，改为封印在本来源卡上。
        ///
        /// 语义＝**替代式**（与「永恒」同族）：替换掉"进墓地"这件事本身，因此该牌的「传闻」触发
        /// **永远不会收集**（`OnEnterGraveyard` 根本没广播）——卡文"其传闻能力不能发动"由此天然成立，
        /// 不需要再单独压制关键词。
        /// 消费点＝`ZoneManager.MoveToGraveyard` 的最前段（`EffectEngine.TryRedirectGraveyardEntry`）。
        /// 筛选由 `SealGraveyardEntryFilter`（`DeckSearchFilter` 语法，如 `关键字:传闻`）给出。
        /// </summary>
        [Export] public bool SealGraveyardEntryInstead { get; set; }

        /// <summary>【WM098-2】配合 `SealGraveyardEntryInstead` 的筛选串（空＝任意牌）。</summary>
        [Export] public string SealGraveyardEntryFilter { get; set; } = "";

        /// <summary>
        /// 【WM098-3·2026-11-30】"离场强制触发：将封印在枯井上的所有**敌方**卡牌洗入其拥有者的牌库"。
        /// true＝本卡离场时，封印在它上面的**敌方**牌改为回各自拥有者牌库并洗牌（缺省行为是回拥有者手牌，
        /// 见 `ZoneManager.DetachSealedCards`）。本方牌仍按缺省规则回手。
        ///
        /// 为什么**不**做成触发（尽管卡面写「离场强制触发」）：离场事件（`OnCardLeft`）在
        /// `RemoveFromAllZones` **之前**广播，触发要等到批次收尾才结算；那时 `DetachSealedCards`
        /// 早已把封印卡按缺省退回手牌、`host.SealedCards` 也清空了 ⇒ 既找不到牌，又会留下
        /// "先回手再进牌库"的事实（与卡文"洗入牌库"矛盾）。故落在**离场连带走向**这一层
        /// （与附属/封印的处置同一处），在"脱离宿主"的同一瞬间决定去向。卡面的「强制」由
        /// "没有第二个去向可选"本身兑现，不需要 `Forced`。
        /// 消费点＝`ZoneManager.DetachSealedCards`，判定入口 `EffectEngine.SealsGoToOwnerDeckOnLeave`。
        /// </summary>
        [Export] public bool SealedCardsToDeckOnLeave { get; set; }

        /// <summary>
        /// 【WM055-2·2026-11-30 / R36·2026-12-01】"当你从手中打出一张法术牌时，**在其结算后**将该牌封印在
        /// 瓦伦丁的储存卡上，而非置于墓地"。true＝本方从手中打出的法术牌**结算完毕并进入墓地之后**，
        /// 由触发效果把它从墓地搬到本来源卡上封印。
        ///
        /// 【R36 裁定】这**不是替代式效应**。用户原话：「触发效果推送的时候在原子锁内，实际结算的时候
        /// 在原子锁释放后这张卡在墓地。所以这张卡描述是有一些问题的，并不是替代式效应。按常规触发效果处理。」
        /// ⇒ 主体事件照常发生：法术牌**真的进墓地**（墓地进场触发照常收集/派发），然后才被搬走。
        /// 旧实现（2026-11-30）在结算收尾直接把"送墓"改道成"封印"，牌从不进墓地——与本裁定冲突，已改。
        ///
        /// 落地的两个时点（都是"结算收尾"本身，不是 `MoveToGraveyard` 的通用替代）：
        ///  · `TurnManager.ResolveEntry` 的事务卡分支（正常结算完毕 → 先送墓、再搬运）；
        ///  · `TurnManager.FlushPendingSorceryCleanup`（效果链挂起后最终收尾 → 同样先送墓、再搬运）。
        /// 刻意**不**覆盖「目标丢失不结算」「被反制」这类路径：卡文写「在其**结算后**」，
        /// 没结算就没有这条触发（那两种情况照常进墓地且不被搬走）。
        /// 消费点＝`EffectEngine.TrySealResolvedSorcery`（判据已改为"此刻在墓地"）。
        ///
        /// 模态：卡文只写「触发：」，**没有**「强制」⇒ 按 2026-11-30 的模态口径 `Forced=false`。
        /// 「而非置于墓地」是**结算后的去向描述**（因为在结算收尾那一刻牌确实会先落到墓地），
        /// 不再当作"没有先入墓地空间"的理由。
        /// </summary>
        [Export] public bool SealPlayedSorceryOnResolve { get; set; }

        /// <summary>This card's pending play cannot be terminated. This does not restrict responses.</summary>
        [Export, System.ComponentModel.DefaultValue(false)]
        public bool PreventStackTermination { get; set; }

        /// <summary>该持续效果生效时，控制者在堆叠中的卡牌和能力不能被终止。</summary>
        [Export] public bool PreventFriendlyStackTermination { get; set; }

        /// <summary>Actors at the attached area skip only the reset step.</summary>
        [Export, System.ComponentModel.DefaultValue(false)]
        public bool SkipAttachedAreaReset { get; set; }

        /// <summary>作用期间禁止事务牌指定本实例为目标。</summary>
        [Export] public bool BlocksSorceryTarget { get; set; }

        /// <summary>阻止相对本附属为敌方的事务牌指定受此结附的角色。</summary>
        [Export] public bool BlocksEnemySorceryTargetingHost { get; set; }

        /// <summary>生效时防止结附角色此后受到的创伤。</summary>
        [Export] public bool PreventsAttachedCharacterTrauma { get; set; }

        /// <summary>该持续效果允许控制者按快速时机打出匹配筛选的附属牌。</summary>
        [Export] public string QuickPlayAttachmentFilter { get; set; } = "";

        [Export, System.ComponentModel.DefaultValue(false)]
        public bool BlockEnemyPlayAtRememberedCost { get; set; }

        /// <summary>持续效果给控制者的隐秘对抗分数修正，以来源为基准求值，无展示牌筛选。</summary>
        [Export, System.ComponentModel.DefaultValue("")]
        public string SecretDuelPlayerBonusExpr { get; set; } = "";

        // ---- 持续光环（D19-③ 打通：影响他者） ----
        /// <summary>
        /// 【2026-09 修复·用户实测 JC059】`AuraFilterExcludeDomain` 的"**未声明**"哨兵
        /// （＝不做领域筛选）。取 -1 是沿用全仓"印刷无魔法领域"的同一约定（见 `CardInstance.RebuildDomains`
        /// 跳过 `-1`）。
        ///
        /// 为什么需要它：该字段**原先默认 `MagicDomain.Mind`**，而枚举里 **Mind == 0**（**没有 `None`**），
        /// 于是"没写领域子句"与"显式排除心灵领域"无法区分 ⇒ **每一张光环卡都静默排除了心灵领域角色**。
        /// 用户实测：JC059（"位于本地区的所有其他本方角色 +1 防御力"）对 JC066 不生效——JC066 的
        /// `MagicDomains=[0]`＝心灵领域，被这条**隐式**排除挡掉了。全仓只有 JC060 显式写过该字段，
        /// 而它同时设了优先级更高的 `AuraRequiresNoDomain=true`（"未印刷任何魔法领域"），
        /// 故"排除某领域"这条分支实际**无人消费** ⇒ 改为**显式声明才生效**。
        /// </summary>
        public const int AuraNoDomainFilter = -1;

        /// <summary>光环型持续：源卡对自身授予 ContinuousGrants 的同时，对其控制者争夺区内其他符合条件的角色也授予同样的 Grants。
        /// 【2026-09 修复】领域排除改为**显式声明才生效**（见 `AuraNoDomainFilter`）：未声明＝不筛领域；
        /// 显式声明某领域＝排除"实例 MagicDomains 已含该域"的角色（判定见 `EffectEngine.IsAuraTargetEligible`）。
        /// 例：JC060 用 `AuraRequiresNoDomain=true`（"所有**未印刷**魔法领域图标的本方角色"）——后者优先级更高。</summary>
        [Export] public MagicDomain AuraFilterExcludeDomain { get; set; } = (MagicDomain)AuraNoDomainFilter;
        /// <summary>是否启用光环型持续（D19-③）：true 时对**来源控制者争夺区内、符合条件的其他角色**授予
        /// `ContinuousGrants`（筛选见 `AuraFilterKeyword` / `AuraFilterOrganization` / `AuraLocalZoneOnly` / 领域排除）。
        ///
        /// ⚠ **源卡自身默认完全不授予**（`RegisterPersistent` 对 `IsAura` 直接走 `ApplyAura` 后 `continue`，
        /// 而 `ApplyAura` 也排除源卡）——旧注释写"先对自身授予、再对他者授予"与实际行为不符（2026-11-02 实测：
        /// XQ031 莫兰大主教自身防御没涨）。卡文写「所有本方 X 角色获得…」且**源卡自己就是 X** 时，
        /// 必须显式 `AuraIncludesSelf = true`，不能指望同时有别的自授予路径。
        /// 卡文写「所有**其他**本方…」时保持缺省 false。</summary>
        [Export] public bool IsAura { get; set; } = false;

        /// <summary>
        /// 【XQ 批H2·2026-11-02】**光环是否也作用于来源卡自身**（缺省 false ＝既有行为逐字不变）。
        ///
        /// 背景：`IsAura` 的缺省语义是"只给他者"（JC105「所有**其他**本方灵体角色」正是这个口径），
        /// 但卡库里有大量「所有本方 X 角色获得…」且源卡**自己就是 X** 的写法（全库 23 处，XQ031 是其首例）。
        /// 那种情况下源卡自己应当享受同一份授予。
        ///
        /// 实现：`RegisterPersistent` 对 `IsAura` 效果不再无条件 `continue`——本标志为 true 时
        /// 继续走**普通持续授予路径**（给源卡自己授予一份，随离场/前提丧失正常注销），
        /// `ApplyAura` 仍然排除源卡 ⇒ **不会重复授予**（写成两处会变成双份 +1 防御）。
        /// </summary>
        [Export] public bool AuraIncludesSelf { get; set; } = false;
        /// <summary>允许光环按普通候选筛选授予来源自身。启用时不另走旧字段的自身授予路径。</summary>
        [Export] public bool AuraFiltersApplyToSource { get; set; } = false;
        /// <summary>光环对象阵营：本方（旧默认）/敌方/双方。</summary>
        [Export] public string AuraRelation { get; set; } = "本方";
        /// <summary>持续禁止提供/获得指定关键词；范围 自身/本地区/全场，只作用正面角色。</summary>
        [Export] public string DeniedKeyword { get; set; } = "";
        /// <summary>运行期许可的来源区（墓地/封印区/资产区）；许可仅给控制者。</summary>
        [Export] public string PlayPermissionZone { get; set; } = "";
        [Export] public string PlayPermissionFilter { get; set; } = "";
        [Export] public bool PlayPermissionSelfOnly { get; set; }

        [Export] public bool PlayPermissionByOwner { get; set; }
        [Export] public bool PlayPermissionRequiresCharacterAttachmentOrOwnCouncil { get; set; }
        [Export] public int PlayPermissionUsesPerTurn { get; set; }
        /// <summary>持续合法性：本方秘社组织不符时规则牺牲自身，不入堆叠；空串不启用。</summary>
        [Export] public string SacrificeUnlessCouncilOrganization { get; set; } = "";
        /// <summary>持续合法性：本方秘社卡名不符时规则牺牲自身。</summary>
        [Export, System.ComponentModel.DefaultValue("")] public string SacrificeUnlessCouncilName { get; set; } = "";
        /// <summary>仅禁止来源控制者从手牌正面打出角色；不影响对手或放置进场。</summary>
        [Export] public bool BlockOwnHandCharacterPlay { get; set; }
        [Export] public bool AllowOpponentInspectOwnPlansAndLocalCovert { get; set; }
        /// <summary>额外一次本方角色的自身死亡触发，按事件卡筛选；每个生效来源加一次。</summary>
        [Export] public string ExtraDeathTriggerFilter { get; set; } = "";
        [Export] public bool AuraKeyByEffect { get; set; }
        /// <summary>按每位玩家自己的秘社标志分别判定；0 不启用（WM093）。</summary>
        [Export] public int DeployBlockedAtExposed { get; set; }
        [Export] public int DeployDiscountAtSecret { get; set; }


        [Export] public string KeywordDenialScope { get; set; } = "自身";
        /// <summary>要求实例具有此领域；-1 不筛。</summary>
        [Export] public MagicDomain AuraFilterDomain { get; set; } = (MagicDomain)(-1);

        /// <summary>光环过滤模式（B2，2026-08-09 修正）：true 时要求目标"完全没有魔法领域"（实例 MagicDomains 为空列表）才受光环影响；
        /// 用于 JC060——"所有未印刷魔法领域图标的本方角色"，也包括有鲜血领域但无心灵领域的角色都不应受影响。
        /// 与 AuraFilterExcludeDomain 互斥：本标志优先（设 true 时忽略 AuraFilterExcludeDomain 的单域排除语义）。</summary>
        [Export] public bool AuraRequiresNoDomain { get; set; } = false;
        /// <summary>独立的印刷领域筛选；false 不筛。true 时只接受模板未印刷有效领域的角色，不读取当前领域。</summary>
        [Export] public bool AuraRequiresNoPrintedDomain { get; set; } = false;

        // ---- 【P3·E】光环筛选扩展（组织 / 关键词 / 仅本地区） ----
        /// <summary>
        /// 【P3·E】光环的**组织筛选**（空＝不限）：非空时只影响 `Organization` 与来源卡模板相同的卡。
        /// 用于 JC038「所有其他本方【王座会】角色获得袭击1」、JC051「所有其他本方鸣钟教派角色获得白星」。
        /// </summary>
        [Export] public string AuraFilterOrganization { get; set; } = "";

        /// <summary>
        /// 【LC 批B2·2026-11-07·LC010 圣公会教堂】光环的**子类别筛选**（空＝不限）：
        /// 非空时只影响**当前子类别**含该值的卡（走 `HasSubCategory`，含运行期授予/形态改写）。
        /// 用途：「持续：所有位于本地区的本方**僧侣**角色获得 +1 防御力」。
        /// 与 `AuraFilterKeyword` 的分工：那是"关键字"（灵体/公开…），本项是"子类别"（人类/僧侣…），
        /// 二者数据源不同，不能互相代替（僧侣不是关键字）。
        /// 【NP02-C·2026-11-15】**逗号分隔 ＝ 并集（OR）**：`"机械,魔像"` 表示"机械角色 ∪ 魔像角色"，
        /// 每个命中目标**只授一次**（走同一条 `ContinuousGrants`）——
        /// ⚠ 不许拆成两条光环来凑：图标虽去重，但 `Attribute` 是**按值累加**的，
        /// 既是机械又是魔像的角色会吃 **+2 战斗**（实测口径见工单 NP02-C）。
        /// 空项跳过；全空项 ⇒ 判定不通过并告警（fail-closed，防 `", ,"` 静默变成"不限"）。
        /// </summary>
        [Export] public string AuraFilterSubCategory { get; set; } = "";

        /// <summary>
        /// 【NP02-D·2026-11-15】光环的**卡牌颜色筛选**（空＝不限）：CQ017 绍朗中尉
        /// 「所有本地区的其他本方**【灰】**角色获得［黑刀］和撤回」。
        ///
        /// 颜色是**独立维度**（`PlayerCardData.Colors`，多色任一命中），不能用子类别凑
        /// （`Enums.CardColor` 9 种：棕/黄/白/绿/灰/紫/蓝/黑/红；`中立`＝棕）。
        /// 逗号分隔＝OR；与其它滤镜（阵营/本地区/子类别/关键词…）**同时生效（AND）**。
        /// 解析统一走 `CardColorNames.TryParse`（与 `DeckSearchFilter` 同一份映射，见 NP02-D 工单）。
        /// 全部项都无法解析 ⇒ 判定不通过并告警（fail-closed）。
        /// </summary>
        [Export] public string AuraFilterColor { get; set; } = "";

        /// <summary>
        /// 【BQ 批4A·BQ035】光环目标身上必须结附至少一张满足 `DeckSearchFilter` 语法的附属
        /// （空＝不限）。用于 BQ035「所有有名为鲜血的附属结附于其上的本方吸血鬼角色获得机动」／
        /// 「所有有装备或武器附属结附于其上的本方吸血鬼角色获得威名」。
        /// </summary>
        [Export] public string AuraRequiresAttachedFilter { get; set; } = "";

        /// <summary>
        /// 【BQ 批4A·MSBQ03】光环候选池切换为附属区（`CardZone.AttachedZone`），作用于场上附属而非争夺区角色。
        /// 与 `AuraAttachedToAreaOnly` 正交：本项涵盖全部场上附属（地区/角色/秘社附属）；后者进一步收窄为仅地区附属。
        /// </summary>
        [Export] public bool AuraTargetsAttachments { get; set; } = false;
        /// <summary>光环作用于资产；也可与附属候选合用。</summary>
        [Export] public bool AuraTargetsAssets { get; set; }
        /// <summary>光环仅授予本方选定的核心角色实例。</summary>
        [Export] public bool AuraTargetsOwnCore { get; set; }

        /// <summary>
        /// 【BQ 批4A·BH042】光环仅作用于「结附于地区上」的附属（`CurrentZone == AttachedZone && AttachedTo == null`）。
        /// 设为 true 时隐含扫描 `AttachedZone`（无需额外置 `AuraTargetsAttachments`）。
        /// </summary>
        [Export] public bool AuraAttachedToAreaOnly { get; set; } = false;

        /// <summary>
        /// 【BQ 批4A·BH042/MSBQ03】光环的**副名（子卡名）精确筛选**（空＝不限），比对 `PlayerTemplate.SubCardName`。
        /// 用于「副名为圣甲虫产业的本方附属」。
        /// </summary>
        [Export] public string AuraFilterSubCardName { get; set; } = "";
        /// <summary>仅授予指定印刷模板的角色。</summary>
        [Export] public string AuraFilterCardUid { get; set; } = "";

        /// <summary>
        /// 【BQ 批4A·MSBQ03】光环逐目标动态缩放表达式（空＝不缩放，恒 1 倍）。
        /// 支持 `"目标封印角色数"`：按目标卡当前封印在其上的角色牌数量逐张缩放 `ContinuousGrants`
        /// （数量为 0 时该目标不获得授予，数量变动时自动差量撤销并重授）。
        /// </summary>
        [Export] public string AuraTargetScaleExpr { get; set; } = "";

        /// <summary>
        /// 【BQ 批4A·BQ030】`OnAttached` 事件的宿主大类门禁（`TargetKind.None`＝不限）。
        /// 走 `CardManager.AcceptsTargetKind(ctx.AttachHost, AttachHostKind)`；结附于地区（`AttachHost == null`）时不命中。
        /// </summary>
        [Export] public TargetKind AttachHostKind { get; set; } = TargetKind.None;

        /// <summary>
        /// 【BQ 批4A·BQ030】`OnAttached` 事件的宿主阵营门禁（空＝不限；`"本方"`/`"敌方"`，未知值 fail-closed）。
        /// 结附于地区（`AttachHost == null`）时不命中。
        /// </summary>
        [Export] public string AttachHostRelation { get; set; } = "";

        /// <summary>
        /// 【BQ031】`OnAttached` 事件的宿主筛选串（`DeckSearchFilter` 语法，空＝不限；如 `"子类别:吸血鬼,忍者"`）。
        /// 结附于地区（`AttachHost == null`）时不命中。
        /// </summary>
        [Export, System.ComponentModel.DefaultValue("")]
        public string AttachHostFilter { get; set; } = "";
        [Export] public bool AttachHostMustBeInSourceArea { get; set; }

        /// <summary>
        /// 【MSBQ01·MS-R01 裁定 B】`OnCardLeft` 触发门禁：仅当离场角色当时结附有至少一张名为「鲜血」的附属时才收集。
        /// </summary>
        [Export, System.ComponentModel.DefaultValue(false)]
        public bool RequireLeftWithAttachedBlood { get; set; } = false;

        /// <summary>
        /// 【NP61·2026-11-18】**视作操控的虚拟附属**（CQ039 超元域「持续：若超元域在本方计分区内，
        /// 则视作你操控一个具有互联网/媒体子类别的附属」）。
        ///
        /// 🔴 **用户裁定（2026-11-18）：虚拟附属「不在场」**——它没有卡实例、不占任何地区、
        /// 不能被指定为目标、不能被消灭/移动/横置、不计入任何"场上角色/附属"的实体统计。
        /// 它**只**对"你操控的某类对象**数量**"这一族计数（`计数:操控:…`）贡献 1，
        /// 用途就是与 WM006「X 等于你所操控的其他互联网、媒体、工程师数量之和」这类持续效果互动。
        ///
        /// 声明形态：`VirtualAttachmentSubCategories = "互联网,媒体"`（逗号＝该虚拟附属**同时具有**的
        /// 子类别集合，供"具有互联网**或**媒体子类别"的匹配用；不是"多个虚拟附属"）。
        /// 生效条件：本卡实例当前区域 == `VirtualAttachmentZone`（缺省 `计分区`）且控制者有效。
        /// 空串＝不启用。判定唯一收口 `Script.Manager.VirtualAttachments.IsActive`。
        /// </summary>
        [Export] public string VirtualAttachmentSubCategories { get; set; } = "";

        /// <summary>虚拟附属的生效区域（缺省 `计分区`）。只支持 `计分区`/`资产区`/`争夺区`，其余 fail-closed。</summary>
        [Export] public string VirtualAttachmentZone { get; set; } = "计分区";

        /// <summary>
        /// 【P3·K22】**牺牲一个角色作为发动/打出代价**（用户 2026-09 口径，见 `SacrificeCostSpec`）：
        /// 非空时该激活能力在发动前必须牺牲一个由**发动者自己选择**的角色（候选/合法性见
        /// `EffectEngine.GetSacrificeCandidates`）；未指定候选时走确定性兜底（第一个合法候选）。
        /// </summary>
        [Export] public SacrificeCostSpec SacrificeCost { get; set; } = null;

        /// <summary>【P3·K5】激活代价：自本方卡牌上移除 N 个（时间）标志（JC044；见 `CounterCostSpec`）。</summary>
        [Export] public CounterCostSpec CounterCost { get; set; } = null;

        /// <summary>
        /// 【NP48·2026-11-17】**牺牲 N 个角色**作为激活的发动代价（CQ027「牺牲三个角色」）——见 `SacrificeManyCostSpec`。
        /// 与 `SacrificeCost`（牺牲一个）是**两个字段**，不要写成"`SacrificeCost` 加数量"：那一个字段的既定语义
        /// 就是"恰好一个"，往上加数字会让既有卡出现静默降级。
        /// 消费点：`EffectEngine.ActivateAbility` 第 2.6 步（门禁）＋第 3.6 步（支付）——
        /// 门禁与支付**必须都判**：只判门禁不支付 ⇒ 白发动；只判支付不门禁 ⇒ 代价付一半。
        /// </summary>
        [Export] public SacrificeManyCostSpec SacrificeManyCost { get; set; } = null;

        /// <summary>
        /// 【秘社批次】激活代价：**从某区域取 N 张牌**（并对其执行一个代价动作）——见 `CardCostSpec`。
        /// 用户 2026-09 口径。覆盖 MSJC010②③（封印区的牌→牌库底）/ MSJC016②（墓地七张→封印在颂亡者上）/
        /// MSJC012① ②（横置三个本方奴仆·吸血鬼角色）。
        /// </summary>
        [Export] public CardCostSpec CardCost { get; set; } = null;

        /// <summary>额外选择并横置一个本方正面角色作为发动代价。空串表示没有此代价。</summary>
        [Export] public string TapCharacterCostFilter { get; set; } = "";

        /// <summary>
        /// 【K11·触发版（2026-09 用户口径 JC061）】**触发类效果的"可选固定费用"**（0＝未声明）。
        ///
        /// 语义：该效果**入堆叠之前**问一次"**是否支付 N**"（**只有是/否两个选项，不需要输入金额**）：
        ///  · 是 → 扣 N 点费用（`PlayerManager.SpendMana`）后照常入堆叠、照常结算；
        ///  · 否 → **该触发不入堆叠**（整条效果不结算，也不扣费）。
        ///
        /// 与 `SacrificeCost` / `CounterCost` / `CardCost`（激活能力的**发动代价**）同类：都是
        /// "**入堆叠之前付清、不在堆叠里结算、不可被响应**"；区别只是本项**可选且金额固定**（那三项是
        /// "候选选择"类代价）。放弃整条效果由更上层的**触发排序窗**负责（`EffectData.Forced`），
        /// 本费用窗**不提供"取消"**。
        ///
        /// 消费点（单一收口）：`TurnManager.EnsureOptionalPayThenPush` / `...Async` —— 两个方法都
        /// **紧邻 `PushTriggerToStack` 调用**，即"**先选完目标、再问支付**"：联机选目标阶段取消时不会白扣费。
        /// 费用不足 → **不弹窗**、直接按"不支付"处理（该触发不入堆叠；绝不替玩家花钱）。
        /// 单机 UI ＝ `（已删除的）IGameUIHooks.PromptOptionalPay`（无实现时 fail-closed＝不支付）；
        /// 联机 ＝ `ChoiceRequest.Kind.ForceChoice` 两按钮列表（天然不带"取消"按钮）。
        /// </summary>
        [Export] public int OptionalPayCost { get; set; } = 0;
        /// <summary>每有一个本方指定秘社标志，可选触发费用减少一点。</summary>
        [Export] public string OptionalPayCostCouncilMarker { get; set; } = "";
        [Export] public bool OptionalPayUsesRenown { get; set; }

        /// <summary>
        /// 【2026-10·JC082 用户口径】**入堆叠前的"是/否"确认**（非支付型"你可以…"）：
        /// 非空 ⇒ 触发在入堆叠前先问来源控制者（两个按钮、**不出现输入框**；文案＝本字符串）；
        /// **选"否"/取消 ⇒ 该触发不入堆叠**（不产生任何堆叠条目、不结算）。
        ///
        /// 与 `OptionalPayCost` 的分工：后者问的是"是否**支付 N**"（要花钱）；本字段问的是
        /// 纯意愿（如 JC082 收藏"本回合中，当你赢得下一次调查对抗时，你可以抓一张牌"⇒"是否抓一张牌？"）。
        /// 两者同时声明时：先问支付（付不起直接放弃），再问本确认。
        /// 单机＝`（已删除的）IGameUIHooks.PromptTwoChoice`；联机＝`ChoiceRequest.Kind.ForceChoice`（是/否两按钮）。
        /// 无 UI/无网关 ⇒ 按"否"处理（fail-closed，绝不替玩家做选择）。
        /// </summary>
        [Export] public string ConfirmPrompt { get; set; } = "";

        /// <summary>
        /// 【P05·2026-11-13 用户裁定 R01】"**下一次**…时"的一次性**机会登记**（写在**能力**上）：
        /// 非空 ⇒ 本条能力"发动被接受且代价付清"之后，在来源卡上登记一次机会（id ＝本字符串）；
        /// 之后由声明了同名 `ConsumeOpportunityId` 的**触发**在**首次匹配**时消费掉。
        /// 登记点与 `MarkAbilityUsedThisTurn` 同点（`EffectEngine.ActivateAbility` 第 4 步）⇒
        /// 费用不足／横置失败／门禁不满足**都不会**留下机会。
        /// 与 `MaxUsesPerTurn` 的区别：后者是"本回合能发动几次"的计数，玩家**拒绝兑现**后计数不变
        /// （⇒ 下一场获胜会再问一次）；本字段记的是"这次发动许下的承诺还剩几次可兑现"，拒绝也算用掉。
        /// </summary>
        [Export] public string GrantOpportunityId { get; set; } = "";

        /// <summary>
        /// 【P05·2026-11-13 用户裁定 R01】"**下一次**…时"的**机会消费**（写在**触发**上）：
        /// 非空 ⇒ 本条触发是某次机会的兑现者；**收集成功那一刻**（`TriggerRegistry` 里
        /// `collected.Add` 之前，即 `ConfirmPrompt` 询问**之前**）消费来源卡上的同名机会。
        /// 因此**玩家选"否"也消费**（卡文是"当**你赢得下一次**…时"，这次获胜已经把"下一次"用掉）。
        /// 条件侧配套谓词 `WinnerIsSelfAndHasOpportunity`（`Param` ＝同一个 id）。
        /// </summary>
        [Export] public string ConsumeOpportunityId { get; set; } = "";

        /// <summary>
        /// 【JC034·2026-10-30 用户口径】`Timing = ContinuousDirect` 时，本效果在**哪个事件点**直接结算。
        /// 消费点（`CombatManager`）按本字段匹配：命中 → 先问来源控制者"是否发动"（`Forced == false` 时），
        /// 选是则当场取目标并 await 结算完成，然后才继续后续流程。
        /// 未声明（`None`）＝不会被任何消费点收集（防"写了持续但没人消费"的静默失效）。
        /// </summary>
        [Export] public ContinuousDirectKind DirectKind { get; set; } = ContinuousDirectKind.None;

        /// <summary>
        /// 【JC034·2026-10-30】"是否发动"的确认文案（`ContinuousDirect` 专用；留空则用默认
        /// 「{卡名}：{效果短描述} —— 是否发动？」）。仅在 `Forced == false` 时使用。
        /// 与 `ConfirmPrompt`（触发入堆叠前的确认）不同：那条走触发管线，本字段在**直接结算**通道里用。
        /// </summary>
        [Export] public string DirectAskPrompt { get; set; } = "";

        /// <summary>
        /// 【秘社批次】**秘社在场期间的静态子类别授予**（用户 2026-09 口径，见 `CouncilStaticGrant`）：
        /// 非空时按该规则对本控制者争夺区内符合条件的卡额外授予子类别（MSJC012"费用≤2 的本方人类获得奴仆类别"）。
        /// 由装配层 `GameInitializer` 的 `OnPostMove` 钩子调用 `EffectEngine.ReevaluateCouncilStaticGrants` 重算。
        /// </summary>
        [Export] public CouncilStaticGrant CouncilStatic { get; set; } = null;

        /// <summary>
        /// 【P3·K1】`ValueExpr="玩家选择"` 时**玩家可输入的数字范围**（含端点；缺省 1～9）。
        /// 用途：JC083「选择一个数字」（用户口径 **A31**：范围 **0～20**）。
        /// 语义要点：`ValueMin=0` 时 **X=0 是合法选择**（该卡文里 X 是"猜测值"而非"数量"，
        /// 故不适用 K1 的"X=0 ⇒ 效果不发动"那条规则——否则无法猜"印刷费用为 0"）。
        /// </summary>
        [Export] public int ValueMin { get; set; } = 1;

        /// <summary>【P3·K1】`ValueExpr="玩家选择"` 的数字上限（含；缺省 9）。</summary>
        [Export] public int ValueMax { get; set; } = 9;

        /// <summary>
        /// 【P3·K3】**持续型伤害重定向**：本卡在场期间，把符合条件的目标"将要受到的伤害"**改为由本卡承受**
        /// （JC077 庇佑圣灵 / JC121 空鸣御守；用户 2026-09 口径：这两张卡是**持续效果**）。
        /// 消费点＝`CardManager.DealDamageToInstance`（伤害唯一收口）经 `EffectEngine.ResolveDamageRedirect`
        /// 查询；被重定向后**不再二次重定向**（防乒乓），但承受方自身的"防止"（灵体/护盾）照常生效。
        /// </summary>
        [Export] public DamageRedirectSpec DamageRedirect { get; set; } = null;

        /// <summary>
        /// 【P3·K4】**持续夺控**（JC036 初拥「持续：你获得受此结附角色的控制权，将该角色的人类类别改为
        /// 吸血鬼类别」）：本卡在场且结附期间，**宿主**的控制者变为本卡控制者（`ZoneManager.ChangeController`
        /// 统一出口，只改 `ControllerId`、拥有者不变、卡不移动地区）。
        /// 生命周期：登记时夺控、注销（来源离场/解除结附/前提丧失）时**归还给拥有者**（卡面 FAQ 原文
        /// "该角色的操控权交还给其拥有者"）。
        /// 用户 2026-09 口径（A16）：**没有写"直到回合结束"的持续效果就持续尽可能久**；
        /// 版本号变化一般伴随初拥离场、被初拥角色离场会让附属的初拥一同进墓地，故**不另设版本号判据**，
        /// 一律由持续效果自身的登记/注销生命周期承担。
        /// </summary>
        [Export] public ControlGainSpec ControlGain { get; set; } = null;

        /// <summary>
        /// 【P3·K4】**实例级形态转换**（JC027 花园地精像"成为一个地精角色" + 白眼/黑刀/黑星/1防御直到回合结束；
        /// JC028 鲜血奴仆"成为一个名为**鲜血**的附属并结附于目标吸血鬼角色"）。
        /// 由 `ActionVerb.TransformForm` 施加到 `CardInstance`（**只改实例**，见 `FormChangeSpec` / 口径 A32）；
        /// 期限含"回合结束"时登记时效项，到期由 `ExpireTurnEndEffects` 撤销形态并还原。
        /// </summary>
        [Export] public FormChangeSpec FormChange { get; set; } = null;

        /// <summary>
        /// 【P3·K20】**持续型"失去图标"**：本卡在场期间，符合条件的卡失去指定能力图标（JC123）。
        /// 应用/还原由 `EffectEngine.ReapplyIconSuppressions` **统一重算**（先精确还原、再按当前局面施加），
        /// 触发点：在册来源增减 / 受影响卡增减标志（`AddCounter`/`RemoveCounter`）/ 进出场 / `ResetAll`。
        /// </summary>
        [Export] public IconSuppressionSpec IconSuppression { get; set; } = null;

        /// <summary>
        /// 【XQ 批M·2026-11-04】**拥有者级类别改写**（XQ015 爱弗罗德庄园）：
        /// 按 `OwnerId` 对**该玩家拥有的每一张牌**（不分区域）改写/追加实例类别。
        /// 生命周期与 `IconSuppression` 同款（挂 `Timing = Continuous` → 登记表；离场/前提丧失注销）。
        /// 消费点＝`CardInstance.HasSubCategory` / `EffectiveSubCategories`（经 `GameInitializer` 装配的钩子）。
        /// </summary>
        [Export] public OwnedSubCategoryRuleSpec OwnedSubCategoryRule { get; set; } = null;

        /// <summary>
        /// 【XQ 批C2·2026-11-02】**持续型图标替换**（XQ013 / XQ043）：本卡在场期间，符合条件的卡把
        /// `SrcIcons` 里的图标改写为 `DstIcon`（数值等价转移）。由 `EffectEngine.ReapplyPersistentIconRewrites`
        /// 统一重算（先精确撤销、再按当前局面施加），触发点与 `IconSuppression` 同一套
        /// （来源登记/注销、场上卡增减、翻面、换局重置）。
        /// 多条＝多组映射（XQ043 三对三写三条）。
        /// </summary>
        [Export] public Array<IconRewriteSpec> IconRewrites { get; set; } = new Array<IconRewriteSpec>();

        /// <summary>
        /// 【P3·K20】**持续型"失去魔法领域图标"**：本卡在场期间，符合条件的卡失去**全部**魔法领域图标
        /// （JC099 / JC101）。由 `EffectEngine.ReapplySuppressions` **统一重算**（先精确还原、再按当前局面施加）；
        /// 领域图标走 `CardInstance.MagicDomains`，抑制期间属性重算也会跳过重填（`AreDomainsSuppressed`）。
        /// </summary>
        [Export] public DomainSuppressionSpec DomainSuppression { get; set; } = null;

        /// <summary>
        /// 【P3·K20】**"印刷文本框视作空白"**（JC101 直视深渊）：本卡在场（结附）期间，符合条件的卡
        /// **失去效果**——即其**印刷效果不再生效**：不再注册持续效果、不再可发动、不再参与触发收集；
        /// 已在堆叠上的条目**照常结算**（用户口径："不影响**已经发动**的效果"）。
        /// 与 `DomainSuppression` 同一套统一重算（`EffectEngine.ReapplySuppressions`），故解除即恢复。
        /// 受影响对象复用 `DomainSuppression.Victim`（同一效果里两者一起声明，对象一致）。
        /// </summary>
        [Export] public bool TextBlank { get; set; } = false;

        /// <summary>
        /// 【P3·K13】**运行期授予的激活能力**（JC019 弥尔顿的镇魔枪：「受此结附的角色…**并获得『快速行动，横置：
        /// 此角色对位于本地区的目标非人类角色造成1点伤害，该伤害不能被防止』的能力**」）。
        /// 语义：本持续效果的**授予落点**（`GrantToHost` → 宿主；否则来源自身）**获得一条激活能力**：
        ///  · 该能力以**获得它的那张卡**为来源（故 `ActivateCondition="横置本角色"` 横置的是**宿主**，
        ///    与 JC019 的 FAQ 一致——横置结附的角色而非武器本身）；
        ///  · 候选/高亮/权威门禁与卡面固有激活能力**同一套**（`ActivateEligibility` / `ActivateAbility`）；
        ///  · 用户 2026-09 口径：宿主原本就有激活效果时，**在既有的"多激活效果选择窗口"里额外增列 1 项**
        ///    （`Arena.OpenAttachmentActivateChoice` 的候选已合并运行期授予项）；
        ///  · 来源卡离场/前提丧失 → `ReapplyGrantedAbilities` 统一重算收回（能力随之消失）。
        /// </summary>
        [Export] public EffectData GrantedAbility { get; set; } = null;

        /// <summary>
        /// 【P3·K15 扩展】**激活能力额外需要一个"目标地区"**（JC117 红眼航班「将目标本方角色移动到**目标地区**」/
        /// JC033 家族传承①「以暗藏者状态置于**目标地区**」）：`Target` 仍声明**卡目标**（角色）；
        /// 本字段为 true 时，发动流程还需由玩家选定一个**地区**，作为本次结算的 `targetAreaId`
        /// （入堆叠时锁定，随 `StackEntry.TargetAreaId` 下发 → `ResolveEffect` 的 `targetAreaId` 参数）。
        /// 未指定时引擎走**确定性兜底**（取第一个合法地区）。
        /// </summary>
        [Export] public bool NeedsAreaTarget { get; set; } = false;

        /// <summary>【P3·K15 扩展】目标地区**必须不同于卡目标所在地区**（JC117 FAQ："不能原地移动"）。</summary>
        [Export] public bool AreaTargetExcludesCardArea { get; set; } = false;

        /// <summary>
        /// 【地区卡·批次3·2026-11-02】**目标地区只能是"相邻地区"**（DQ018 加州一号公路授予的
        /// 「行动，横置：移动至**相邻地区**」）。
        ///
        /// 口径（本工程地区是**线性槽位**）：相邻＝槽位编号 ±1，且**不含来源卡自己所在地区**。
        /// 消费点＝`EffectEngine.GetLegalAreaTargets`（候选枚举与权威门禁共用同一实现）。
        /// 未声明 `NeedsAreaTarget` 时本标志无意义（没有"目标地区"可选）。
        /// </summary>
        [Export] public bool AreaTargetAdjacentOnly { get; set; } = false;

        /// <summary>
        /// 【LC 批B4·2026-11-08】**目标地区须具有指定子类别**（如「目标**黄昏**地区」＝ `"黄昏"`）。
        /// 空串＝不限（缺省，老卡逐字不变）。首用：LC013 远古先祖的回应。
        ///
        /// 唯一判据＝`EffectEngine.IsLegalPlayAreaTarget(areaUid, tmpl)`（打出侧）与
        /// `EffectEngine.GetLegalAreaTargets`（激活/触发侧）——两处都读 `AreaManager.AreaHasSubCategory`。
        /// 地区子类别来自**地区模板** `AreaTemplate.SubCategories`（TK002 黄昏界域会授予「黄昏」），
        /// 不是卡牌自身的子类别。
        /// </summary>
        [Export] public string PlayAreaSubCategory { get; set; } = "";

        /// <summary>仅限定能力所选目标地区的子类别，不限制这张卡的正常打出地区。
        /// JZ066 的入墓触发只能选水域，但角色本身仍可打出到普通地区。空＝不限。</summary>
        [Export] public string AreaTargetSubCategory { get; set; } = "";

        /// <summary>
        /// 【毁灭地区·2026-11-09 用户口径】**目标地区必须"已毁灭"**（其上有一个毁灭标志）。
        /// 首用：JZ034 猪猡以自帕帕洛特②「每当另一个角色死亡时，在**目标已毁灭地区**上放置一个本方势力标志」。
        ///
        /// 判定唯一收口＝`AreaManager.IsAreaDestroyed`（标志存在地区卡实例的 `Counters["毁灭标志"]` 上）。
        /// 消费点＝`EffectEngine.GetLegalAreaTargets`（候选枚举与权威门禁共用），候选池因此**不含**未毁灭的地区
        /// ——不能只靠结算时复检，否则玩家会看到一个"选了也白选"的候选。
        /// 未声明 `NeedsAreaTarget` 时本标志无意义。
        /// </summary>
        [Export] public bool AreaTargetDestroyedOnly { get; set; } = false;

        /// <summary>
        /// 【地区卡·批次3·2026-11-02】**地区卡专用**：本持续效果的 `ContinuousGrants` / `GrantedAbility`
        /// 作用于**该地区内的所有角色（双方都在内）**——卡文写法「持续：**所有位于本地区的角色**获得…」
        /// （DQ022 集体潜意识之海＝灵体；DQ018 加州一号公路＝「行动，横置：移动至相邻地区」）。
        ///
        /// 为什么需要独立标志：已有的 `IsAura` 光环**只作用于来源控制者**的角色，且来源必须是争夺区里的卡；
        /// 而地区卡实例由 `AreaManager` 自持、**不在任何 Zone 里**（`RegisterPersistent` 的普通扫描天然扫不到），
        /// 故地区卡的持续授予由 `EffectEngine.ReapplyAreaWideKeywordGrants` /
        /// `ReapplyGrantedAbilities` 的"地区卡分支"单独施加与撤销（幂等重算，与其它统一重算同款）。
        ///
        /// 施加范围：该地区内**正面朝上**、类别含「角色」的卡（暗藏者不提供/不获得持续规则，与全局口径一致）。
        /// </summary>
        [Export] public bool AreaWideGrants { get; set; } = false;

        /// <summary>
        /// 【地区行动能力·2026-11】`EffectTiming.AreaActivated` 的**代价**：横置一张「位于本地区」的角色。
        ///
        /// 卡文写法：「行动1，**横置一个位于本地区的角色**：进行一次隐秘对抗」（DQ014 古城瓦莱塔 / DQ019 梦之回廊）。
        /// 三条口径：
        ///  · 候选＝该地区内**正面朝上**、类别含「角色」、**未横置**、且 **`ControllerId == 发动者** 的卡；
        ///  · 发动者自己选（多个候选时由服务端逐项问，`ChoiceRequest.Kind.SelectTarget`）；代价在**入堆叠之前**支付；
        ///  · 无合法候选 ⇒ 拒绝发动（fail-closed，不白扣费用）。与「横置本角色」（`ActivateCondition`）不是一回事：
        ///    后者横置的是**来源卡自己**，本标志横置的是**别的卡**。
        /// </summary>
        [Export] public bool TapAreaCharacterCost { get; set; } = false;

        /// <summary>
        /// 【2026-10·提示文字】**效果级**的选择窗提示（一句话说明"选中后会怎样"，作为括号补充展示）。
        /// 与 `TargetSlot.Hint` 的分工：多目标槽卡（JC092/JC133/JC021）用**槽级**提示；
        /// 无槽位的"取地区目标"流程（如机动 `Maneuver()`、JC117 移动）用**效果级**提示。
        /// 二者皆空 ⇒ UI 用中性兜底文案（"请点击一个高亮的地区。"）。
        /// 消费点＝`TriggerInteractionCoordinator`（单机触发/激活取目标窗）＋ `ChoiceRequest.SlotHint`（联机）。
        /// </summary>
        [Export] public string Hint { get; set; } = "";

        /// <summary>
        /// 【P3·K21·JC041】**发动前提：来源卡必须处于"暗藏者"状态（背面朝上）**。
        /// 卡文「**快速暗藏者行动2**：令禁婆由暗藏者状态现身。你只能在其位于水域地区时发动此能力。」
        /// 用户口径（A29 追问答复）：这是**暗藏者专用**的激活能力——"**区别于其他效果大多正面在场才能生效，
        /// 这个效果只有作为暗藏者时可以激活**"。消费点＝`ActivateEligibility`（候选/可发动）＋
        /// `EffectEngine.ActivateAbility`（权威门禁）。
        /// </summary>
        [Export] public bool RequireSourceCovert { get; set; } = false;

        /// <summary>
        /// 【P3·K21·JC041】**发动前提：来源卡所在地区须具有指定地区子类别**（空＝不限；本卡＝`水域`）。
        /// 判定经 `AreaManager.AreaHasSubCategory`（读地区卡模板 `AreaCardData.SubCategories`）。
        /// </summary>
        [Export] public string RequireSourceAreaSubCategory { get; set; } = "";

        /// <summary>
        /// 【2026-10 用户口径·威名/声望】**触发前提：来源卡必须【未横置】**（横置的角色不提供其词条）。
        /// 本卡文依据：声望卡文"若你比对手操控更多**未横置**的声望角色"（JC070/JC011/JC067/JC076/JC080/JC095），
        /// 以及项目既有口径"横置的卡不提供任何能力"（`AreaStatsCalculator`）。
        /// 消费点＝`TriggerRegistry` 收集阶段（横置 ⇒ 该条**不收集**，不进触发排序窗；与暗藏模式门禁同层）。
        /// 由 `KeywordEffects.WeiMing()` / `Renown()` 声明（两词条同办）。
        /// </summary>
        [Export] public bool RequireSourceUntapped { get; set; } = false;

        /// <summary>
        /// 【2026-11·JC061】`OnMove` 触发**只承接"从另一个地区移动而来"**（机动／夺控等场地区域变更），
        /// 忽略"非场地区 → 争夺区"的**进场型移动**。
        ///
        /// 为什么需要：`ZoneManager.MoveToArea` 对"手牌/堆叠/封印区 → 争夺区"会**同时**广播
        /// `EnterTrigger`（第 551 行）和 `OnMove`（第 568 行，判据是"来源不是争夺区"）。
        /// 若同一张卡把「进入一个地区」同时挂在两个时机上，**打进场地一次会触发两次**
        /// （两次费用询问、两次取目标）。故：进场交给 `EnterTrigger` 变体，`OnMove` 变体只处理真正的"移动"。
        /// 判定只看 `TriggerContext.ExtraString`（OnMove 里存的正是**来源地区 UID**，进场型移动为空）。
        /// 消费点＝`TriggerRegistry` 收集阶段（与 `TriggerCovertMode`/`RequireSourceUntapped` 同层）。
        /// </summary>
        [Export] public bool OnMoveFromAreaOnly { get; set; } = false;

        /// <summary>进场能力也可在正面角色从另一争夺地区移入时收集。</summary>
        [Export] public bool ObserveCrossAreaMove { get; set; } = false;
        /// <summary>事件目的地区子类别（逗号 OR）；可另允许已毁灭地区。不声明时不筛选。</summary>
        [Export] public string EventAreaSubCategories { get; set; } = "";
        [Export] public bool EventAreaDestroyedAlternative { get; set; }

        /// <summary>
        /// 【XQ 批次·2026-10-31】**触发前提：事件卡须满足的筛选**（空＝不限）。
        /// 语法复用 `DeckSearchFilter`（如 `子类别:法师`、`类别:角色`、`卡名:XQ005_…`，
        /// 多个条件用 `,` 连接＝AND），对**引发本次触发的那张卡**求值（`TriggerContext.EffectiveContextCard`，
        /// 进场/死亡/移动类即"刚进场/刚死亡/刚移动的那张"）。
        ///
        /// **为什么放在收集阶段而不是 `Condition`**：`Condition.Predicate` 在**结算时会被重新求值**，
        /// 而那时 `TriggerContextCard` 可能已经落到"玩家选定的目标"上（触发路径的
        /// `StackEntry.StackEffect.TargetCardUid` 只承载事件卡，一旦有选定目标，上下文语义就变了）。
        /// 实测：把"必须本方法师进场"写成谓词，收集阶段判 true、结算阶段拿**目标卡**重判 ⇒ 判 false ⇒
        /// 效果整条被 `ElseBranch` 吞掉（"触发进栈了却什么都没做"）。事件卡是**过去发生的既成事实**，
        /// 不会在结算时改变 ⇒ 判定只在收集阶段做一次（与 `TriggerCovertMode` / `RequireSourceUntapped` 同层）。
        ///
        /// 用途：XQ005 天火的捷列娃（`子类别:法师` + 本方 + 含自身）；全库同族 10 张
        /// （"每当另一个本方邪教徒进场时…""每当一个本方声望角色进场时…"）。
        /// </summary>
        [Export] public string EventCardFilter { get; set; } = "";
        [Export, System.ComponentModel.DefaultValue(false)]
        public bool EventCardRequiresFieldCharacter { get; set; }
        [Export] public bool EventCardMustBeOwnCore { get; set; }
        [Export] public bool EventAreaMustBeTask { get; set; }
        /// <summary>要求事件牌此刻具有公开，包括当前满足前提的条件公开。</summary>
        [Export, System.ComponentModel.DefaultValue(false)]
        public bool EventCardMustBePublic { get; set; }

        /// <summary>打出旁听也接受由效果驱动的暗藏者现身（R57，WM041）。</summary>
        public bool ListenForEffectRevealAsPlay { get; set; }
        /// <summary>事件发生时必须为暗藏者或秘密计划；不在结算时复查。</summary>
        [Export] public bool EventFaceDownOnly { get; set; }
        [Export] public bool FirstMarkerThisTurnOnly { get; set; }
        /// <summary>仅收集胜者本回合第一次赢得隐秘对抗的事件。</summary>
        [Export, System.ComponentModel.DefaultValue(false)]
        public bool FirstSecretDuelWinThisTurnOnly { get; set; }
        /// <summary>死亡必须由这张来源卡的袭击造成。</summary>
        [Export, System.ComponentModel.DefaultValue(false)]
        public bool OwnLethalStrikeOnly { get; set; }

        /// <summary>发动前由玩家选定需支付的法力数值，结算以该数值作为代价数量。</summary>
        [Export, System.ComponentModel.DefaultValue(false)]
        public bool VariableManaCost { get; set; }
        /// <summary>卡文允许取零时，保留其余动作并按零计算。</summary>
        [Export, System.ComponentModel.DefaultValue(false)]
        public bool AllowZeroValue { get; set; }
        /// <summary>事件致因为敌方；不以受害者归属代替致因。</summary>
        [Export] public bool EventCausedByEnemy { get; set; }
        /// <summary>封印的宿主须为本方角色或附属。</summary>
        [Export] public bool SealedOnFriendlyCharacterOrAttachment { get; set; }
        /// <summary>封印的宿主须为本方秘社（`CouncilZone` 且与监听卡同控制者；供 BQ005/BQ010 等使用）。</summary>
        [Export] public bool SealedOnFriendlyCouncil { get; set; }
        /// <summary>封印事件宿主种类；None 不筛。独立于旧组合门禁与引发玩家归因。</summary>
        [Export] public TargetKind SealedHostKind { get; set; } = TargetKind.None;

        /// <summary>宿主相对监听来源的控制关系。空值表示不限，适用于封印事件。</summary>
        [Export] public string SealedHostRelation { get; set; } = "";
        /// <summary>
        /// 【BQ 批4B·BQ093】封印事件宿主的卡属性筛选（`DeckSearchFilter` 语法，如 `"类别:附属;副名:圣甲虫产业"`）。
        /// 仅在非空时启用；`ctx.SealedHost` 为空或不命中筛选则不收集。缺省空串对既有卡零影响。
        /// </summary>
        [Export, System.ComponentModel.DefaultValue("")]
        public string SealedHostFilter { get; set; } = "";
        /// <summary>
        /// 【WM 批P·2026-11-19】`OnSealed` 的**宿主必须是本卡**（卡文「每当有卡牌被封印在**幽明生**上时」）。
        ///
        /// 与 `SealedHostKind` 的分工：那个只筛宿主的**种类**（角色/附属…），本字段筛**身份**（就是这张卡）。
        /// 为什么必须单独有：`OnSealed` 是"任何一张卡被封印都广播"，而该时机的自身语义门禁按
        /// `card == ctx.SourceCard` 判——`SourceCard` 是**被封印的那张牌**、不是宿主 ⇒
        /// 「被封印在**本卡**上」这类效果**永远收集不到**（写成 `SealedHostKind` 只会变成"任何角色被封印都触发"）。
        /// 门禁位置：`TriggerRegistry` 收集侧，放行自身语义 + 精确收紧 `ctx.SealedHost == card`。
        /// 缺省 `false` ⇒ 既有 `OnSealed` 行为逐字不变。
        /// </summary>
        [Export] public bool SealedHostIsSelf { get; set; }
        /// <summary>本卡被封印时，使用封印前所在区域判断此能力是否生效。</summary>
        [Export] public bool ObserveSelfSealOnField { get; set; }
        /// <summary>被封印的事件牌在封印前须具有生效的灵体关键词。</summary>
        [Export] public bool SealedCardMustBeSpirit { get; set; }
        /// <summary>本卡须为本次隐秘对抗展示牌；缺参与者信息不放行。</summary>
        [Export] public bool SecretDuelParticipantOnly { get; set; }

        /// <summary>在场上监听对抗结束，普通触发结算前保留本方展示的牌。</summary>
        [Export] public bool KeepOwnDuelShownUntilTrigger { get; set; }


        /// <summary>
        /// 【XQ 批次·2026-10-31】事件卡与本条效果的**来源卡**之间的阵营关系：
        /// `""`＝不限 / `"本方"`＝同控制者 / `"敌方"`＝不同控制者。配合 `EventCardFilter` 使用。
        /// </summary>
        [Export] public string EventCardRelation { get; set; } = "";

        /// <summary>
        /// 【2026-11-28·成为目标】**事件主体**（"被指定的那张卡"）的筛选，语法同 `EventCardFilter`
        /// （复用 `DeckSearchFilter`：`;`＝AND、`,`＝OR，未知字段 fail-closed）。
        ///
        /// 为什么需要与 `EventCardFilter` 分开：`OnBecomeTarget` 的上下文里有**两张卡**——
        /// 事件主体（被指定的角色）与事件卡（指定它的那张牌）。卡文常同时约束两者，
        /// 例如 CQ007「当一个**本方吸血鬼或法师角色**成为**敌方事务牌**的目标时」：
        /// 前面那半是主体、后面那半是事件卡。既有 `EventCardFilter` 只能筛事件卡，
        /// 主体侧只有 `EventCardMustBeSelf` / `EventCardIsAttachHost` 这类**特例**，写不出"任一本方吸血鬼"。
        ///
        /// 判定对象＝`ctx.SourceCard`（无则 `ctx.ContextCard`）；声明了但取不到主体 ⇒ fail-closed。
        /// 缺省空 ⇒ 不筛，对既有卡零影响。
        /// </summary>
        [Export] public string EventSubjectFilter { get; set; } = "";

        /// <summary>
        /// 【2026-11-28·成为目标】事件主体与本条效果来源卡的阵营关系：
        /// `""`＝不限 / `"本方"`＝同控制者 / `"敌方"`＝不同控制者；其它取值 fail-closed 并报错
        /// （与 `EventCardRelation` 同一套解析口径，避免"拼错静默放行全场"）。
        /// </summary>
        [Export] public string EventSubjectRelation { get; set; } = "";
        [Export] public bool EventSubjectRequiresFaceUpCharacter { get; set; }
        [Export] public bool EventRequiresCardPlay { get; set; }
        internal int GrantedTriggerSourceVersion { get; set; } = -1;

        /// <summary>
        /// 【XQ 批次·2026-10-31】事件卡**须不是**本条效果的来源卡（卡文"当**另一个**…进场时"）。
        /// 缺省 `false`＝允许"事件卡就是本卡"（卡文「天火的捷列娃**或另一个**本方法师角色进场时」
        /// 这种把自身也算进去的写法，见 XQ005）。
        /// </summary>
        [Export] public bool EventCardExcludeSelf { get; set; } = false;

        /// <summary>
        /// 【XQ 批E·2026-11-03】事件卡**必须就是**本条效果的来源卡（卡文「**死亡触发**：…」＝这张卡自己死时）。
        /// 与 `EventCardExcludeSelf` 互为正反面，两者都只在**收集阶段**判（同 `EventCardFilter` 的理由：
        /// 事件卡是既成事实，写进 `Condition` 会在结算时按目标卡重判而失效）。
        ///
        /// 为什么必须有：`OnCardDied` 的收集会扫**所有**场上卡（"每当**另一个**本方角色死亡时…"这类
        /// 旁观效果需要它），而「死亡触发」的语义是"本卡自己死亡"。缺了这道门禁，任何一张卡死亡都会把
        /// 全场带「死亡触发」的卡一起触发（全库 20 张「死亡触发」卡，含本批 XQ012/XQ017）。
        /// </summary>
        [Export] public bool EventCardMustBeSelf { get; set; } = false;

        /// <summary>
        /// 【LC 批B4·2026-11-07】事件卡必须是本卡的**结附宿主**（卡文「当**受此结附的角色**死亡时…」）。
        ///
        /// 为什么需要：`EventCardMustBeSelf` 是"本卡自己死"，而这条卡文的主语是**宿主**。
        /// 宿主死亡会连带把附属带走（附属也进墓地、也走一次 `ResolveDeath`），但附属自己那次死亡的
        /// 事件卡是**它自己**，不是宿主。不另开一个开关就只能用 `EventCardRelation`/`EventCardFilter`
        /// 近似（宿主是"任意角色"⇒ 表达不出来）。
        ///
        /// **只在收集阶段判**（同 `EventCardFilter` 的理由：事件卡是既成事实）。判定用
        /// `self.AttachedTo == eventCard` —— 死亡广播发生在**卡还在场上、结附关系尚未清除**的时点
        /// （`CardManager.ResolveDeath` 第 1 步 vs 第 2 步离场），故此刻引用仍成立。
        /// 缺省 `false` ＝旧行为逐字不变。首用：LC009 辟邪十字架。
        /// </summary>
        [Export] public bool EventCardIsAttachHost { get; set; } = false;

        /// <summary>
        /// 【LC 批B6·2026-11-08】事件卡必须**与本卡在同一地区**（卡文「当…进入**本地区**时…」）。
        ///
        /// 判定基准用**触发那一刻的快照**：`TriggerContext.SourceAreaAtTrigger`（进场＝进入的地区），
        /// 快照缺失时回退 `eventCard.ZoneDetailId`。**不**用实时 `ZoneDetailId` 判"事件卡当前在哪"——
        /// 进场即死的卡在窗口打开时已在墓地，实时值会被清空（与 B5 受伤快照同款理由）。
        ///
        /// **只在收集阶段判**（同 `EventCardFilter`：事件卡是既成事实，写进 `Condition` 会在结算时
        /// 按"玩家选定的目标"重判而失效）。缺省 `false` ＝旧行为逐字不变。首用：LC002 程安国第 4 条。
        /// </summary>
        [Export] public bool EventCardSameAreaAsSelf { get; set; } = false;

        /// <summary>
        /// 【NP67·2026-11-18】事件卡**身上须有**指定标志（卡文「当一个**其上有锁定标志的**敌方角色或暗藏者离场时…」）。
        /// 空串（缺省）＝不限，对既有卡零影响。
        ///
        /// 为什么必须是新字段：`EventCardFilter` 走 `DeckSearchFilter`，而那张语法的字段表里
        /// **没有"标志"维度**（只有 子类别/类别/关键字/组织/卡名/名称/派系/颜色/图标/领域/朝向/状态），
        /// 表达不出来；写进 `Condition` 又会在结算时按"玩家选定的目标"重判（本字段族全部注释的共同理由），
        /// 而 `OnCardLeft` 结算时事件卡已离场。
        ///
        /// 判定读 `CardInstance.HadCounterAtDeath`：**快照优先、无快照读当前**——
        /// 正好覆盖"`OnCardDied` 广播前已抓快照"与"`OnCardLeft` 读实时值"两种情形，不另开口径。
        /// 标志名按引擎既有的「锁定标志／锁定标记」别名口径双向匹配。
        /// **只在收集阶段判**。首用：CQ018 任秋雨②。
        /// </summary>
        [Export] public string EventCardHasCounter { get; set; } = "";

        /// <summary>
        /// 【CQ-F10·CQ018③】离场等事件卡门禁：仅限离场前为「角色或暗藏者」（位于争夺区的正面角色或暗藏者）。
        /// 排除附属、封印区卡等非角色非暗藏者对象；配合 `TriggerContext` 离场前快照使用（正面翻背同样命中）。
        /// 缺省 false 不限，对既有卡零影响。
        /// </summary>
        [Export] public bool EventCardMustBeCharacterOrCovert { get; set; } = false;

        /// <summary>
        /// 【BH 批4·BH010/011/055（BH-R01 裁定 A）】`OnMarkerPlaced` 的放置来源能力标签门禁
        /// （逗号分隔，如 `"威名"` 或 `"声望,威名"`；空串＝不限，对既有卡零影响）。
        /// 仅在收集阶段校验 `TriggerContext.PlacementSourceTag` 是否命中列表中的任一标签；
        /// 无来源标签（如 `BH010` 独立触发额外放置的势力标志）或不匹配时一律跳过，天然防无限循环。
        /// </summary>
        [Export]
        [System.ComponentModel.DefaultValue("")]
        public string RequiredPlacementSourceTags { get; set; } = "";

        /// <summary>OnMarkerPlaced 所需的标志名，支持逗号分隔的印刷别名。</summary>
        [Export] public string RequiredPlacedMarkerNames { get; set; } = "";
        [Export] public int RequiredPlacedMarkerThreshold { get; set; }
        [Export] public string RequiredPlacedMarkerThresholdExpr { get; set; } = "";
        [Export] public bool RevealSecretPlanOnTrigger { get; set; }

        /// <summary>OnMarkerPlaced 只响应由此能力控制者实际放置的标志。</summary>
        [Export] public bool RequireMarkerPlacedByController { get; set; }

        /// <summary>
        /// 【LC 批B4·2026-11-08】**「先兆（从手中展示此牌）」**：手牌行动发动时先把**本卡公开显示**给双方。
        ///
        /// 语义边界（与 `RevealCardPublicly` 的既有口径一致）：展示**不改变任何规则状态**
        /// —— 不进公开区、不翻面、不刷版本号、不离开手牌，只是产生一条公开信息事件
        /// （`UiNotificationBus.NotifyCardRevealed` + `GameSnapshot.RevealLog`，联机也会下发）。
        /// 因此它**不是代价**，也不影响 `RequireSourceVersionUnchanged`。
        ///
        /// 时机：`EffectEngine.ActivateAbility` 里**全部门禁与代价都通过之后、入堆叠之前**——
        /// 发动被拒时绝不展示。缺省 `false` ＝旧行为逐字不变。首用：LC014 米达伦。
        /// </summary>
        [Export] public bool OmenReveal { get; set; } = false;

        /// <summary>
        /// 【LC 批B6·2026-11-08】本效果里的 **`Uncover`（现身/翻面）动作仍须满足忠诚需求**。
        ///
        /// 卡文背景（LC002 程安国第 4 条）：「你可以令其现身，**且不需支付其费用，但仍需满足其忠诚需求**」。
        /// `Uncover` 动作是效果驱动的翻面，`CardManager.RevealCard` 不收牌面费用或校验忠诚，现身税独立处理。
        /// （费用是**玩家付费现身**通道 `TurnManager.RevealCovert` 的职责，效果驱动的翻面从不收费）。
        /// 于是"免付费"天然成立，缺的只是**忠诚那道闸**：本开关把它补回来。
        ///
        /// 关闭时（缺省 `false`）`Uncover` 动作行为**逐字不变**（全库既有 Uncover 效果不受影响）。
        /// 消费点两处，口径同源：
        ///   · 收集阶段（`TriggerRegistry`）：忠诚不满足 ⇒ **不收集**，不弹"是否发动"（避免选了却什么都不发生）；
        ///   · 结算阶段（`EffectEngine` 的 `Uncover` 分支）：权威复检，不满足 ⇒ `MarkActionIneffective` 且不翻面。
        /// 判定用 `PlayerManager.CanPayLoyalty(控制者, 模板)`（与付费现身 `RevealCovert` 同一判据）。
        /// </summary>
        [Export] public bool UncoverRequiresLoyalty { get; set; } = false;

        /// <summary>
        /// 【XQ 批M·2026-11-04】事件卡的名字必须等于**本卡记住的那个名字**
        /// （`CardInstance.NamedCardName`；XQ026 通缉令「强制触发：每当**该名称**的角色进场时…」）。
        ///
        /// 与 `EventCardFilter` 同在**收集阶段**判：事件卡是既成事实，写进 `Condition` 谓词会在结算时
        /// 按目标卡重判（本项目已踩过多次）。记住的名字为空 ⇒ fail-closed 不收集。
        /// </summary>
        [Export] public bool EventCardNameMatchesRemembered { get; set; } = false;

        /// <summary>
        /// 【XQ 批M·2026-11-04】本条效果的**作用对象就是引发事件的那张卡**（XQ026 通缉令
        /// 「每当该名称的角色**进场**时…**消灭该角色**」）。
        ///
        /// 为什么要这个开关：进场类事件的 `TriggerContext.ContextCard` 缺省为 **null**（`ContextCard`
        /// 只承载"结附宿主"等附属语义，事件卡放在 `SourceCard` 上）⇒ 收集出来的条目 `TargetCardUid` 为空
        /// ⇒ 结算时 `Destroy{"目标"}` 拿到 null（实测日志「Destroy 目标为空，跳过」）。
        /// 打开本开关后收集阶段改写 `ctx.EffectiveContextCard`（＝`ContextCard ?? SourceCard`）的 UID。
        ///
        /// 缺省 `false` ＝ 收集仍写 `ctx.ContextCard`（**旧行为逐字不变**）。只影响"要不要选目标"之外的
        /// 第三个问题——"这条效果默认指着谁"，与 `NeedsSelection` 正交（本卡卡文没有选择动作）。
        /// </summary>
        [Export] public bool TargetIsEventCard { get; set; } = false;

        /// <summary>
        /// 【XQ 批M·2026-11-04】本效果结算前要**先问玩家说出一个角色牌名称**
        /// （XQ026 通缉令「进场触发：说出一个角色牌名称」）。
        ///
        /// 走与"玩家选择数字/指示物类别"同一套**挂起-续算**通道：`EffectEngine` 在动作序列执行前弹
        /// `ChoiceRequest.Kind.TextInput`（输入框 + 模糊匹配下拉，用户 2026-11-04 口径），
        /// 回包写入 `_playerChosenCardName`，再由动作 `ActionVerb.RememberCardName` 落到实例字段上。
        /// 取消/无 UI ⇒ 该效果**不发动**（fail-closed，绝不替玩家编一个卡名）。
        /// </summary>
        [Export] public bool ChooseCardName { get; set; } = false;

        /// <summary>
        /// 【P3·E】光环的**关键词筛选**（空＝不限）：非空时只影响具有该关键字（运行期授予 ∪ 卡面固有）的卡。
        /// 用于 JC105「所有其他本方灵体角色获得白星」。
        /// </summary>
        [Export] public string AuraFilterKeyword { get; set; } = "";

        /// <summary>
        /// 【P3·E】是否**只影响本地区**（与来源卡同一地区）的卡：true 时用于 JC059
        /// 「**位于本地区**的所有其他本方角色获得+1防御力」；缺省 false＝来源控制者的**全部**争夺区角色
        /// （"所有其他本方角色"，如 JC038/JC051/JC105）。
        /// </summary>
        [Export] public bool AuraLocalZoneOnly { get; set; } = false;

        /// <summary>光环只授予争夺区中的暗藏者。未声明时沿用普通光环的正面口径。</summary>
        [Export, System.ComponentModel.DefaultValue(false)]
        public bool AuraCovertOnly { get; set; } = false;

        /// <summary>可在每次调查或势力对抗算分前选择计入本卡的对应战斗图标。</summary>
        [Export, System.ComponentModel.DefaultValue(false)]
        public bool MayUseStrengthIconsInOtherContests { get; set; }

        /// <summary>
        /// 【D05 WM030·2026-11-28】光环只作用于**站在已毁灭地区上**的目标（逐卡按**它自己**所在地区判）。
        ///
        /// 为什么不能复用其它筛选：`AuraLocalZoneOnly` 比的是**来源卡**的地区，`PrereqKind.SelfAreaDestroyed`
        /// 读的也是**来源卡自己**所在的地区 —— 卡文「所有位于**已毁灭的地区**的本方邪教徒角色」
        /// 要求的是"谁站在废墟上就给谁"，与来源无关（WM030 一直因此阻塞）。
        /// 判定走 `AreaManager.IsAreaDestroyed(目标.ZoneDetailId)`；目标没有地区（附属/秘社/离场）⇒ 不通过（fail-closed）。
        /// </summary>
        [Export] public bool AuraRequiresAreaDestroyed { get; set; } = false;

        // ---- 静止/禁止专用（D19-⑤） ----
        [Export] public Array<StaticEffect> StaticEffects { get; set; } = new Array<StaticEffect>(); // 静止/禁止效果（不能被装备结附等）

        // ---- 结算要素 ----
        [Export] public TargetSpec Target { get; set; } = new TargetSpec();

        /// <summary>
        /// 【P3·D】持续授予的**落点**：`true` ＝ 授予**结附的宿主**（卡文"受此结附的角色获得X"，JC073/JC116）；
        /// 缺省 `false` ＝ 授予来源卡自身。宿主不存在（附属未结附于卡，如结附秘社/地区）时**不授予**（用户 2026-09 口径）。
        /// </summary>
        [Export] public bool GrantToHost { get; set; } = false;
        /// <summary>持续禁止指定结附宿主的来源领域；-1 不启用。</summary>
        [Export] public MagicDomain BlocksHostTargetingFromDomain { get; set; } = (MagicDomain)(-1);

        /// <summary>
        /// 【P3】持续性的**玩家级费用修正**（卡文"**每个回合中**你所打出的**第一张**某类牌，其所需费用减少1"）：
        /// 非空时，本持续效果在注册期间为**来源控制者**挂一条费用修正（全局限定条件见 `Filter`）。
        /// `PerTurn=true` ＝"**每回合可再生的一次性**"：消费后本回合失效、**下回合自动恢复**，
        /// 时效终结＝来源卡离场。覆盖 JC026 洛特尼科夫。见 <see cref="ContinuousCostModSpec"/>。
        /// </summary>
        [Export] public ContinuousCostModSpec ContinuousCostMod { get; set; } = null;

        /// <summary>
        /// 【CQ029·2026-11-21】持续性的**忠诚替代许可**（卡文"持续：你所打出或付费现身的独有角色牌，
        /// 可以用【绿】【红】【紫】来替代任意种类忠诚需求"）。
        ///
        /// 非空时，本持续效果在本卡处于生效区且前提满足期间，为**来源控制者**提供一条替代规则；
        /// 查询入口＝`EffectEngine.GetLoyaltySubstitutions`，判定＝`PlayerCardData.ValidateLoyalty` 的
        /// 三参重载（**1:1 点数替代**，口径见 `LoyaltySubstitutionSpec`）。
        /// </summary>
        [Export] public LoyaltySubstitutionSpec LoyaltySubstitution { get; set; } = null;

        /// <summary>
        /// 【MSWM04②·2026-12-01】持续性的**颜色忠诚忽略**（卡文"持续：忽略所有本方卡牌上的所有【紫】忠诚需求"）。
        ///
        /// 非空时（中文颜色名，如「紫」），本持续效果在本卡处于生效区且前提满足期间，该来源控制者的
        /// 卡牌**该颜色的忠诚需求按不存在处理**（其余颜色/领域需求仍须精确满足——卡文忽略的只是【紫】）。
        /// 查询入口＝`EffectEngine.GetIgnoredLoyaltyColors`，判定＝`PlayerManager.CanPayLoyalty`
        /// 的"精确匹配 → 忽略颜色重判 → 替代"三段顺序（忽略颜色插在替代之前：需求不存在就不需要替代）。
        /// </summary>
        [Export] public string IgnoreLoyaltyColor { get; set; } = "";

        /// <summary>
        /// 【P3】一次性**待触发承诺**（卡文"本回合中，当你…**下一次**…时，你可以…"）：
        /// 非空时，本效果**结算时不执行普通动作**，而是把这份承诺登记到 `EffectEngine` 的承诺表；
        /// 对应时机首次出现且归属本卡控制者时兑现一次（走正常触发管线），并在到期点（本回合结束）自动作废。
        /// 见 <see cref="PendingEffectSpec"/>。覆盖 JC082 索亚之书②。
        /// </summary>
        [Export] public PendingEffectSpec Pending { get; set; } = null;

        /// <summary>
        /// 【2026-11·JC024】**动作序列结算后**登记"**下一个准备步骤开始时直接现身**"（`CardManager.RevealCard`，
        /// **不入堆叠**、不询问优先权、不支付任何费用）。
        ///
        /// 与 `Pending` 的区别（用户 2026-11 口径："修改为类似回合结束效果失效的时点，在下回合准备阶段
        /// 开始时直接将 JC024 现身，不进入堆叠"）：
        ///  · `Pending`：承诺在时机出现时**兑现成一条触发** ⇒ 走触发排序窗 → 入堆叠 → 双方让过 → 结算；
        ///  · 本字段：时机出现时**直接执行**（等同"回合结束效果失效"那种自动清理时点），玩家没有响应窗口。
        /// 语义落地＝`EffectEngine.RegisterNextTurnReveal` / `ProcessNextTurnReveals`，
        /// 由 `TurnManager.DoPrepare` 在 `OnTurnStarted` 广播**之前**调用（"准备步骤开始时"＝该步骤的第一步）。
        /// 只在**下一个**准备步骤兑现（登记回合 &lt; 当前回合才执行），且兑现时卡必须
        /// **仍是争夺区里的暗藏者、且版本号与登记时（潜伏之后）一致**——潜伏之后任何 BumpVersion
        /// （翻面现身再翻回去/离场回场/夺控/子类别变更…）都视为"已不是当初那个暗藏者"，承诺作废
        /// （用户 2026-11-05 口径）；实例被重建时按 UID 取当期实例，不认旧引用。
        /// </summary>
        [Export] public bool RevealSelfAtNextPrepare { get; set; } = false;

        // ---- 【K15】多目标槽位（替代单个 Target 的"多槽位"模式；为空＝沿用上面的单目标语义） ----
        /// <summary>
        /// 【K15·多目标】多槽位目标声明（`TargetSlot`：每个槽＝一个目标描述 + 是否可留空）。
        /// 非空即启用"多目标模式"：取目标时**逐槽**收集（每槽最多 1 个目标，可留空的槽允许不选），
        /// 全部选完后进入**确认面板**，确认通过才入堆叠（用户 2026-09 口径）。
        /// `Kind = Area` 的槽表示"目标地区"，其选中值落到 `StackEntry.TargetAreaId`；
        /// 卡类槽的选中值落到 `StackEntry.TargetCardUids`（有序，与槽序一致）。
        /// </summary>
        [Export] public Array<TargetSlot> TargetSlots { get; set; } = new Array<TargetSlot>();

        /// <summary>
        /// 【K15】多目标模式下**至少要填几个槽**（默认 0＝可以一个都不选；JC021＝1）。
        /// 不满足时：打出阶段直接判"不合法"（不能打出），结算阶段按"目标丢失/不成立"处理。
        /// </summary>
        [Export] public int MinChosenSlots { get; set; } = 0;

        /// <summary>
        /// 【NP25·2026-11-20·CQ004】多槽位改为「**按动作顺序执行**」而不是"逐槽跑整条序列"。
        ///
        /// 缺省 `false` ＝ 既有语义（`ExecuteMultiTargetActions`：整条动作序列对**每个**已选中的卡目标各跑一遍，
        /// JC021／哨兵②／XQ020 逐字依赖该行为，**不得改变**）。
        ///
        /// `true` ＝ 动作序列**只跑一遍**，每个动作各自读自己的槽：
        ///  · `EffectAction.TargetSlot > 0` ⇒ 该动作的 `target` ＝ 第 N 槽（1-based）选中的卡；
        ///    该槽没选/目标已丢失 ⇒ `target = null`（动作自行跳过，**不影响其余动作**）；
        ///  · `TargetSlot == 0`（缺省）⇒ `target = null`（"抓一张牌""洗牌"这类与目标无关的动作）。
        ///
        /// 为什么必须有这个模式：卡文「牺牲计划：抓1；目标角色回手；消灭目标附属」要在**一条效果**里
        /// 操作两个不同 `TargetKind` 的卡（角色＋附属）。逐槽跑整条序列会让"抓1"跑两遍、Bounce/Destroy
        /// 各误伤另一张（`ExecuteMultiTargetActions` 的循环体）；而"一条效果只能声明一个 Kind"又让
        /// 单目标模型表达不了两个目标。顺序模式是唯一能两者兼得的形态。
        ///
        /// 结算前的合法性复检走 `MultiTargetSlots.ValidateCountsOnly`（只判必选槽/最少数量），
        /// **不重判每槽的 `IsLegal`**：激活时已经判过，结算期目标丢失/控制者变化按"该动作跳过"处理
        /// （用户 2026-11-20 口径：「两个取对象效果如果丢失对象不影响剩余效果结算」）。
        /// </summary>
        [Export] public bool SequentialSlots { get; set; } = false;

        [Export] public EffectCondition Condition { get; set; } = new EffectCondition();
        [Export] public Array<EffectAction> Actions { get; set; } = new Array<EffectAction>();
        [Export] public string Duration { get; set; } = "瞬时"; // 常驻/瞬时/直到回合结束

        // ---- 【K16】模式分支（"选择一项"；为空＝无模式分支，沿用上面的 Target/Actions） ----
        /// <summary>
        /// 【K16·模式分支】本效果的可选模式（卡文"选择一项：·… ·…"）。非空时：
        /// **模式在打出时选定（付费之前）**，选定后入堆叠**不可更改**；结算只执行所选模式的目标/动作。
        /// 见 `StackEntry.ModeIndex`、`TurnManager.BeginModeCardPlay` / `PlayModeCardAsync`、
        /// `（已删除的）IGameUIHooks.PromptEffectMode` / `ChoiceRequest.Kind.SelectEffectMode`。
        /// </summary>
        [Export] public Array<EffectMode> Modes { get; set; } = new Array<EffectMode>();

        /// <summary>是否有模式分支。</summary>
        public bool HasModes => Modes != null && Modes.Count > 0;

        // ---- 【NP02-E·2026-11-21】"选择两项，你可以重复选择同一项"（CQ028 咒欲之门） ----
        /// <summary>
        /// 【NP02-E】本效果要**选几项**模式（缺省 1＝旧的"选择一项"）。
        ///
        /// `&gt;1` 时进入"多模式"路径：打出阶段**逐项**问模式（可重复选同一条）＋ 逐项取该模式的目标，
        /// 结果落成 `StackEntry.ModePicks`（按项的下标 ＋ 按项的目标）；结算阶段**逐项独立**执行
        /// （用户 2026-11-21 Q6 口径：按顺序结算，其中一项丢目标不影响另一项）。
        ///
        /// 与 `ModeIndex` 的关系：`ModeIndex` 是**单个**下标，语义固定为"选择一项"，被堆叠区卡文显示、
        /// `EffectDisplayText`、`SecretPlanRule.FaceDownModeIndex` 消费 ⇒ **不得改它的语义**。
        /// 多模式只在 `ModePicks` 非空时生效，`ModeIndex` 保持 -1。
        /// </summary>
        [Export] public int ModePickCount { get; set; } = 1;
        /// <summary>允许在达到此下限后结束选择，上限仍为 ModePickCount；按印刷顺序结算。</summary>
        [Export] public int ModePickMinimum { get; set; }
        /// <summary>激活宣告时依序选零到指定数量的无目标模式；缺省走原有单模式入口。</summary>
        [Export] public int ActivationModePickLimit { get; set; }

        /// <summary>
        /// 【NP02-E】多选时**允许重复选同一条**（卡文"你可以重复选择同一项"）。
        /// `false`（缺省）＝每项只能选不同模式；仅在 `ModePickCount &gt; 1` 时有意义。
        /// </summary>
        [Export] public bool ModePickRepeatable { get; set; } = false;

        /// <summary>【NP02-E】是否走"多模式"路径（`ModePickCount &gt; 1` 且确有模式）。</summary>
        public bool HasMultiModePick => HasModes && (ModePickCount > 1 || ModePickSharedArea);

        /// <summary>所有选项共享一个先于模式选择而锁定的地区（各子效果首槽）。</summary>
        [Export] public bool ModePickSharedArea { get; set; }

        /// <summary>对方达到该暴露数量时自动选全部选项；0 沿用既有模式选择。</summary>
        [Export] public int ModePickAllAtOpponentExposure { get; set; }

        // ---- 【WM084·2026-12-01】"**每位玩家**选择一项或多项，并各自执行" ----
        /// <summary>
        /// 【WM084】**每位玩家各选一项或多项**的选项表（非空即走本通道，`Target`/`Actions`/`Modes` 不再参与）。
        ///
        /// 与 `Modes` 的区别（两者不能混用）：
        ///  · `Modes` ＝ **一个**玩家（施术者）在打出时选一项，选定后入堆叠不可改（`ModeIndex`）；
        ///  · 本字段 ＝ **每位玩家各自**在结算时逐项被问"是否执行这一项"，各自执行自己选中的项
        ///    （卡文「每位玩家选择一项或多项，并各自执行」，用户 2026-12-01 裁定：
        ///    **三项依次问是/否**，第三项在选中后再取目标）。
        ///
        /// 顺序：玩家按 `每位玩家` 的统一口径（**先手优先**）；同一玩家内按本数组顺序**逐项**询问。
        /// 至少一项：卡文没有"可以不做"，故某玩家把全部可做项都拒绝时**再问一轮**（提示必须选一项），
        /// 仍全拒绝 ⇒ 由服务端确定性执行**第一个可做项**（绝不让"一项或多项"退化成"零项"）。
        /// 某项当前不可做（`EffectMode.RequirePredicate` 不成立 / 无可选目标）⇒ **不问**。
        /// </summary>
        [Export] public Array<EffectMode> EachPlayerItems { get; set; } = new Array<EffectMode>();

        /// <summary>【WM084】是否走"每位玩家各选一项或多项"通道。</summary>
        public bool HasEachPlayerItems => EachPlayerItems != null && EachPlayerItems.Count > 0;

        // ---- 【K13】"袭击X"标记（供触发收集时把多个袭击来源**合并叠加**为一个触发） ----
        /// <summary>
        /// 【K13】本效果是否是"袭击X"关键词产生的效果（由 `KeywordEffects.Strike(amount)` 置位）。
        /// 收集阶段据此把**卡面自带袭击 + 运行期授予的袭击**合并为**一个**触发（数值叠加，用户 2026-09 口径：
        /// "已有袭击1 被授予袭击1 → 变为袭击2"）。
        /// </summary>
        [Export] public bool IsStrike { get; set; } = false;

        /// <summary>【K13】袭击的数值（`IsStrike=true` 时有效；＝该来源提供的袭击点数）。</summary>
        [Export] public int StrikeAmount { get; set; } = 0;

        // ---- 【JC124·构筑级全局触发】（"只要这张牌**一开始加入玩家卡组**就能触发"） ----
        /// <summary>
        /// 【JC124】本效果是**构筑级（卡组级）全局触发**：**只要该卡在开局时位于某玩家的卡组内**，
        /// 该玩家就登记一次本效果，此后**无论这张牌本身身处何处（牌库/手牌/场上/墓地）都照样生效**
        /// （卡文"该能力在尼古拉斯·勒梅离场后仍然生效"）。
        ///
        /// 与普通触发的两点区别（也是本字段存在的理由）：
        ///  · **收集方式**：不走"扫描场上卡实例"的常规触发收集（否则本卡在场时会与构筑级登记**重复收集**），
        ///    改由 `Script/Manager/DeckLevelTriggerRule` 在事件发生时按"已登记玩家"合成触发
        ///    （登记点＝`DeckManager` 装载卡组时；**同一玩家加入多张同名牌也只登记一次**）；
        ///  · **来源卡**：堆叠条目的来源＝该玩家卡组里的那张实例（因此**堆叠上显示的是本卡的卡图**）。
        /// </summary>
        [Export] public bool DeckLevelRegistration { get; set; } = false;

        /// <summary>取第 i 个模式（越界/无模式返回 null）。</summary>
        public EffectMode ModeAt(int index)
            => HasModes && index >= 0 && index < Modes.Count ? Modes[index] : null;

        /// <summary>本次结算（按模式）实际生效的目标声明：有模式分支且指定了模式 → 该模式的目标；否则 `Target`。</summary>
        public TargetSpec TargetFor(int modeIndex)
            => ModeAt(modeIndex)?.Target ?? Target;

        /// <summary>本次结算（按模式）实际生效的动作序列：有模式分支且指定了模式 → 该模式的动作；否则 `Actions`。</summary>
        public Array<EffectAction> ActionsFor(int modeIndex)
            => ModeAt(modeIndex)?.Actions ?? Actions;

        // ---- 备注 ----
        [Export] public string FaqNote { get; set; } = "";

        /// <summary>
        /// 【2026-11·堆叠区精确卡文】**本效果**对应的卡文小段（可选，空＝未填）。
        ///
        /// 为什么需要单独字段：卡面 `PlayerCardData.Effects` / `AreaCardData.WinTriggerEffect` 是"整段全文"，
        /// 且一段里可能塞多个效果（实测 20 个 JC 文件如此）、或含 FAQ；`EffectDataList` 是结构化效果，
        /// 二者**没有可靠的一一对应**（数量/顺序都会错位）。因此堆叠区要显示"这次结算的到底是哪句卡文"，
        /// 只能由作者在 `Build` 里显式填写本字段。
        ///
        /// 显示优先级（`StackManager.ToSnapshot` → `StackEntryUI.ResolveEffectText`）：
        ///   `Modes[ModeIndex].CardText`（分支精确）→ `CardText`（单条精确）→ 来源卡整段卡文 → 旧占位文本。
        /// 空值完全保持旧行为（回退整段/占位），不填也不影响结算。
        /// </summary>
        [Export] public string CardText { get; set; } = "";
    }
}
