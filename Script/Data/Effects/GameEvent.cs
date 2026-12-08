namespace Script.Data.Effects
{
    /// <summary>
    /// 触发领域事件（监听总线事件类型）。
    /// 与 EffectTiming（数据声明用时机）解耦：一个 GameEvent 可映射到某一 EffectTiming，
    /// 由 TriggerRegistry.MapEventToTiming 维护映射。新增触发时机时，在此枚举追加值即可，
    /// 控制器与 TriggerRegistry 核心逻辑无需改动（参见 触发系统_监听总线vs轮询_评估与改造方案.md）。
    /// </summary>
    public enum GameEvent
    {
        /// <summary>任意卡被打出（反应触发上下文）。映射到 EffectTiming.OnCardPlayed。</summary>
        OnCardPlayed,

        /// <summary>对抗前优先权窗口（机动触发）。映射到 EffectTiming.ManeuverTrigger。</summary>
        ManeuverTrigger,

        // ===== 以下为后续可扩展时机（总线已就绪，待对应业务点 Emit 即可接入） =====

        /// <summary>卡牌进入争夺区/场上。映射到 EffectTiming.EnterTrigger。</summary>
        EnterTrigger,

        /// <summary>卡牌现身（暗藏→公开）。映射到 EffectTiming.UncoverTrigger。</summary>
        UncoverTrigger,

        /// <summary>卡牌死亡/离场。后续可新增 EffectTiming.OnCardDied 并映射。</summary>
        OnCardDied,

        /// <summary>某地区被赢取。后续可新增 EffectTiming.OnAreaWon 并映射。</summary>
        OnAreaWon,

        /// <summary>回合开始。后续可新增 EffectTiming.OnTurnStarted 并映射。</summary>
        OnTurnStarted,

        /// <summary>回合结束。映射到 EffectTiming.OnTurnEnded（已启用映射）。</summary>
        OnTurnEnded,

        // ============================================================
        // ⚠️ 下方为 2026-08-05 总线补全批次新增事件，与 EffectTiming 新增时机一一对应。
        // 命名原则：事件名（GameEvent）与时机名（EffectTiming）尽量同名，降低映射维护成本。
        // 每个事件需在 TriggerRegistry.EventToTiming 中登记映射，未登记的事件 Emit 时不会触发任何卡。
        // ============================================================

        /// <summary>抓牌（抽牌）事件发生。映射到 EffectTiming.OnDraw。
        /// 触发语义：本角色/玩家抓牌动作完成时广播，供"当你抓牌时"类旁观者卡响应。</summary>
        OnDraw,

        /// <summary>弃牌（手牌弃置）事件发生。映射到 EffectTiming.OnDiscard。
        /// 触发语义：卡牌从手牌区进入弃牌堆/墓地时广播，供"手牌触发/当你弃牌时"类卡响应。</summary>
        OnDiscard,

        /// <summary>指示物放置事件发生。映射到 EffectTiming.OnMarkerPlaced。
        /// 触发语义：任意指示物被放置到卡/区域时广播，供"当指示物被放置"类卡响应。
        /// 高频场景须配合 D-1 熔断与触发链死循环复核。</summary>
        OnMarkerPlaced,

        /// <summary>封印施加事件发生。映射到 EffectTiming.OnSealed。
        /// 触发语义：一张卡被施加封印状态时广播，供"当卡牌被封印"类卡响应（全卡封印语义 ~149 处）。</summary>
        OnSealed,

        /// <summary>【转生·2026-11-09】**进入墓地**事件发生。映射到 EffectTiming.OnEnterGraveyard。
        /// 触发语义：卡进入墓地（`ZoneManager.MoveToGraveyard` ＝唯一出口）后广播，
        /// 覆盖"消灭/牺牲/弃置/搬运/从牌库磨牌"**任意形式**。
        /// 与 `OnDiscard` 的分工：那个只看手牌弃置；本事件看**所有来源**。</summary>
        OnEnterGraveyard,

        /// <summary>【JZ 批 I·2026-11-11 用户裁定"可以增加广播"】**离开墓地**事件发生。
        /// 映射到 EffectTiming.OnLeaveGraveyard。
        /// 触发语义：卡从墓地移动到**任何其它区域**（回手 / 返场 / 回牌库）时广播。
        /// 触点＝`ZoneManager.RemoveFromAllZones`（所有区域移动的唯一出口），判据＝
        /// "原区 == 墓地 且 目标区 != 墓地"。
        /// 与 `OnEnterGraveyard` 对称；与 `OnCardLeft`（离开**场上**）互不覆盖。</summary>
        OnLeaveGraveyard,

        /// <summary>场上移动事件发生。映射到 EffectTiming.OnMove。
        /// 触发语义：卡牌在场上区域/位置变更完成时广播，供"当移动时"类卡响应。</summary>
        OnMove,

        /// <summary>终止（反制/Counter）事件发生。映射到 EffectTiming.OnCounter。
        /// 触发语义：一张卡/效果被快速行动终止时广播，供"被终止时"类反应卡响应（关联 T9 反应箭头、D-2）。</summary>
        OnCounter,

        /// <summary>非死亡离场事件发生。映射到 EffectTiming.OnCardLeft。
        /// 触发语义：卡牌因回手/封印移除/移出游戏等非死亡原因离开战场时广播，供"当离开战场时"类卡响应。
        /// 与 OnCardDied 互斥：死亡走 OnCardDied，此处仅收非死亡离场。</summary>
        OnCardLeft,

        /// <summary>战斗对抗获胜事件发生。映射到 EffectTiming.OnCombatWon。
        /// 触发语义：CombatManager.ResolveWinner 结算战斗(Strength 类型)对抗分出胜者后广播，
        /// 供威名类效果（战斗对抗获胜触发）响应。ctx.TriggeringPlayerId=胜者玩家Id，ctx.TargetAreaId=战斗地区UID。
        /// 【后续拓展·B 预留】调查对抗获胜 → OnInvestigationWon；势力对抗(Power)获胜 → OnPowerWon；
        /// 同样携带 TriggeringPlayerId(胜者)+TargetAreaId(地区)，复用 WinnerIsSelf 条件链路。</summary>
        OnCombatWon,

        /// <summary>【P3】势力对抗结束事件发生。映射到 EffectTiming.OnPowerCombatEnded。
        /// 触发语义：**一次势力对抗结束时**广播（**无论胜负、含平局**；与 `OnCombatWon` 不同——后者只在"分出胜者的战斗对抗"后发）。
        /// 供【声望】响应："每个势力对抗结束后，由该地区拥有较多声望角色的一方给该地区添加一个势力标记"。
        /// ctx.TargetAreaId = 进行该次势力对抗的地区；ctx.TriggeringPlayerId = 0（无胜者语义；声望由条件自行比较双方声望角色数）。</summary>
        OnPowerCombatEnded,

        /// <summary>
        /// 【P3·调查对抗获胜】（2026-09 补齐：原为"后续拓展·B 预留"）映射到 `EffectTiming.OnInvestigationWon`。
        /// 触发语义：`CombatManager` 结算**调查对抗（Investigation）**分出胜者后广播（**平局/0:0 不广播**），
        /// 与 `OnCombatWon`（只覆盖战斗对抗 Strength）并列。ctx.TriggeringPlayerId=胜者玩家Id，
        /// ctx.TargetAreaId=该调查对抗所在地区；`SourceCard=null`（由收集阶段按"在场卡"各自注入 source）。
        /// 供 JC072「当你赢得**其所参与**的调查对抗时…」类效果响应（条件
        /// `WinnerIsSelfInSameAreaWithSelfParticipating`：在争夺区 + 本方获胜 + **未横置**）。
        /// </summary>
        OnInvestigationWon,

        /// <summary>
        /// 【P3·"被潜伏/翻面时"】卡牌**翻面为暗藏者**（`CardInstance.SetCovert(true)` 经状态中枢
        /// `CardChangeKind.CovertChanged`）时广播。映射到 `EffectTiming.OnLatent`。
        /// 触发语义：**自身**语义（只有"被潜伏的那张卡"自己的 `OnLatent` 效果会被收集，与进场/现身同款）；
        /// 反方向（暗藏→正面）由既有的 `UncoverTrigger` 承担，本事件**只在 IsCovert 变 true 时**发。
        /// ctx.SourceCard=被潜伏的卡，ctx.TargetAreaId/SourceAreaAtTrigger=其所在地区（供"本地区"类效果）。
        /// 覆盖 JC054「潜伏强制触发：对本地区其他角色各 1 点伤害」。
        /// </summary>
        OnLatent,

        /// <summary>
        /// 【隐秘对抗·用户 2026-10-31】**一次隐秘对抗分出胜者**时广播。映射到 `EffectTiming.OnSecretDuelWon`。
        /// 触发语义：`ctx.TriggeringPlayerId`＝获胜方；`SourceCard=null`（收集阶段按在场卡注入）。
        /// **平手 / 跳过不结算 ⇒ 不广播**（无胜者语义）。触点＝`SecretDuelRule` 完成奖励后。
        /// </summary>
        OnSecretDuelWon,

        /// <summary>
        /// 【隐秘对抗·用户 2026-10-31】**一次隐秘对抗结束**时广播（奖励处理完毕、展示牌回底之前）。
        /// 映射到 `EffectTiming.OnSecretDuelEnded`。**含平手**（`TriggeringPlayerId = -1`）。
        /// "双方中有一方无手牌 ⇒ 对抗不发生"属未发生，两个事件都**不**广播。
        /// </summary>
        OnSecretDuelEnded,

        /// <summary>
        /// 【LC 批B5·2026-11-08】**一张卡实际受到「伤害」**时广播（不含创伤；被防止／重定向前的那笔不广播）。
        /// 映射到 `EffectTiming.OnDamaged`。触点＝`CardManager.DealDamageToInstance` 写入伤害**之后立刻**发
        /// （用户口径：不能等整批伤害跑完补发；整批分配已由 `BeginTriggerBatch` 合并开窗）。
        /// `ExtraInt`＝本次落地的伤害点数，供 `ValueExpr="事件数量"`（LC007「造成**等量**的创伤」）取值。
        /// `SourceCard`/`ContextCard`＝受伤卡；`SourceAreaAtTrigger`＝受伤时所在地区（"本地区"基准）。
        /// </summary>
        OnDamaged,

        /// <summary>
        /// 【LC 批B5·2026-11-08】**一张卡实际受到「创伤」**时广播。映射到 `EffectTiming.OnTrauma`。
        /// 规则书 §13.1：创伤不是伤害 ⇒ 与 `OnDamaged` 互斥，绝不互相触发（也是防反弹链死循环的第一道闸）。
        /// 其余口径同 `OnDamaged`（LC006「受到创伤时抓两张牌」）。
        /// </summary>
        OnTrauma,
        OnTapped,
        OnInspected,
        OnDestroyed,
        /// <summary>
        /// 【2026-11-28·成为目标】**一张卡被某张牌指定为目标**时广播（触点＝`TurnManager.PlayCard` 入栈后，
        /// 逐卡目标各广播一次）。映射到 `EffectTiming.OnBecomeTarget`。
        /// 上下文：`SourceCard`/`ContextCard` ＝**被指定的那张卡**（事件主体），`CauseCard` ＝**指定它的那张牌**
        /// （事件卡门禁 `EventCardFilter`/`EventCardRelation` 筛的就是它），`TriggeringPlayerId` ＝ 打出者。
        /// </summary>
        OnBecomeTarget,
        OnFirstSecretDuelEnded,
        /// <summary>
        /// 【CQ-F02·NP09】**同一次牌库入墓动作的批次事件**（一张或多张牌从同一玩家牌库置入墓地后合批广播一次）。
        /// 映射到 `EffectTiming.OnDeckCardsEnteredGraveyard`；逐张 `OnEnterGraveyard`（传闻/转生）保持不变。
        /// `BatchCards` 承载本次批次实际从牌库进入墓地的牌，`TriggeringPlayerId`＝牌库拥有者。
        /// </summary>
        OnDeckCardsEnteredGraveyard,
        /// <summary>
        /// 【BQ 批4A·BQ030】**附属结附落地事件**（一张附属在 `ZoneManager.AttachAndRegister` 完成宿主绑定并落地后广播）。
        /// 映射到 `EffectTiming.OnAttached`；`SourceCard`/`ContextCard`＝该附属，`AttachHost`＝结附宿主（结附地区时为 null）。
        /// </summary>
        OnAttached,
        OnTaskAreaWon,
        OnSecretDuelEndingBeforeShownReturn,
        OnCoreAbilityInvoked,
        OnStrikeStacked,
    }
}
