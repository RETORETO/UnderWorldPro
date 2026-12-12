using Godot;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 触发广播薄封装层（D39）：集中所有"游戏行为 → 广播触发事件"的 Emit 点，
    /// 避免出现触发行为散落在各 Manager 内、难以检索与统一维护的问题。
    ///
    /// 分层约定：
    ///   - 触发动作（Emit）：统一走本文件，由对应游戏行为方调用；
    ///   - 触发收集/分发/时机映射/条件判定/入栈：仍集中在 TriggerRegistry.cs。
    ///
    /// 新增触发广播点时，优先在此追加方法，不要在业务代码里直接 new TriggerContext + Emit。
    /// 【MVC 收口】原 static class → 实例：构造注入 GameEventBus，由 Composition Root 装配，
    /// 各 Manager（ZoneManager/CardManager/CombatManager/TurnManager）经 SetTriggerEmitPoints 持有实例。
    /// </summary>
    public class TriggerEmitPoints
    {
        private readonly GameEventBus _bus;

        /// <summary>显式注入的 EffectEngine 引用（静态单例治理：核心逻辑不再依赖 EffectEngine.Instance）。</summary>
        public Script.Manager.EffectEngine EffectEngineRef { get; set; }

        /// <summary>未显式注入时回退静态 Instance（向后兼容）。</summary>
        private Script.Manager.EffectEngine EE => EffectEngineRef ?? Script.Manager.EffectEngine.Instance;

        public TriggerEmitPoints(GameEventBus bus)
        {
            _bus = bus;
        }

        /// <summary>
        /// 进场触发（EnterTrigger）：卡从非场地区进入争夺区、或暗藏者现身时广播。
        /// 对应 TriggerRegistry.EventToTiming 中 EnterTrigger → EnterTrigger 的映射。
        /// </summary>
        /// <param name="zoneAtTrigger">触发时来源卡所在区域：争夺区进场=AreaZone（默认），附属进场=AttachedZone。</param>
        public void EnterTrigger(CardInstance card, int controllerId, string areaDetailId, CardInstance attachedTo = null,
            CardZone zoneAtTrigger = CardZone.AreaZone)
        {
            if (card == null) return;
            _bus.Emit(GameEvent.EnterTrigger, new TriggerContext
            {
                SourceCard = card,
                ContextCard = attachedTo,
                TargetAreaId = areaDetailId ?? "",
                TriggeringPlayerId = controllerId,
                // 【触发语义】进场＝"触发时来源在该区"（进入的地区/附属区）。即便该卡因持续效果**进场即死**、
                // 窗口打开时已在墓地，进场触发也必须照常收集与结算。
                SourceZoneAtTrigger = zoneAtTrigger,
                SourceAreaAtTrigger = areaDetailId ?? "",
            });
        }

        /// <summary>
        /// 现身触发（UncoverTrigger）：暗藏者翻面揭示（不移动地区）时广播。
        /// 对应 TriggerRegistry.EventToTiming 中 UncoverTrigger → UncoverTrigger 的映射。
        /// </summary>
        public void UncoverTrigger(CardInstance card, int controllerId, string areaDetailId,
            CardZone zoneAtTrigger = CardZone.AreaZone)
        {
            if (card == null) return;
            _bus.Emit(GameEvent.UncoverTrigger, new TriggerContext
            {
                SourceCard = card,
                ContextCard = null,
                TargetAreaId = areaDetailId ?? "",
                TriggeringPlayerId = controllerId,
                SourceZoneAtTrigger = zoneAtTrigger,
                SourceAreaAtTrigger = areaDetailId ?? "",
            });
        }

        /// <summary>
        /// 战斗对抗获胜触发（OnCombatWon）：战斗(Strength 类型)对抗结算分出胜者后广播。
        /// 对应 TriggerRegistry.EventToTiming 中 OnCombatWon → OnCombatWon 的映射。
        /// 按 D1 约定：此处不填 SourceCard（由 TriggerRegistry 收集时按"在场威名卡"各自注入 source）；
        /// 仅携带胜者玩家(TriggeringPlayerId)与战斗地区(TargetAreaId)，供威名类效果条件 CombatWinnerIsSelf 判定。
        /// Emit 前开启【威名】放置去重窗口 ⇒ 单次战斗对抗内每控制者每地区只放 1 枚。
        /// </summary>
        public void OnCombatWon(int winnerPlayerId, string areaUid)
        {
            // 放置去重·广播窗口：Emit 前开启【威名】窗口（只清该标签的桶）
            // ⇒ 同一控制者多个威名在同一地区、本次广播内只落地 1 枚（与「声望」各自分桶、互不干扰）。
            EE.BeginPlacementDedupWindow(PlacementDedupTags.WeiMing);

            _bus.Emit(GameEvent.OnCombatWon, new TriggerContext
            {
                SourceCard = null,
                ContextCard = null,
                TargetAreaId = areaUid ?? "",
                TriggeringPlayerId = winnerPlayerId,
            });
        }

        /// <summary>
        /// 【P3·调查对抗获胜】触发（OnInvestigationWon）：**调查对抗（Investigation）结算分出胜者后**广播。
        /// 对应 `TriggerRegistry.EventToTiming` 中 `OnInvestigationWon → OnInvestigationWon` 的映射。
        /// 与 `OnCombatWon`（只覆盖战斗对抗）并列；**平局 / 0:0 不 Broadcast**（无胜者语义，由调用方把关）。
        /// 按 D1 约定：此处不填 `SourceCard`（由 `TriggerRegistry` 收集时按"在场卡"各自注入 source）；
        /// 仅携带胜者玩家(TriggeringPlayerId)与对抗地区(TargetAreaId)，供 `WinnerIsSelfInSameArea` 判定。
        /// </summary>
        public void OnInvestigationWon(int winnerPlayerId, string areaUid)
        {
            // 放置去重·广播窗口：Emit 前开启【智谋】窗口（只清该标签的桶）
            // ⇒ 同一控制者多个智谋在同一地区、本次调查对抗内只落地 1 枚（与威名/声望各自分桶、互不干扰）。
            EE?.BeginPlacementDedupWindow(PlacementDedupTags.ZhiMou);

            _bus.Emit(GameEvent.OnInvestigationWon, new TriggerContext
            {
                SourceCard = null,
                ContextCard = null,
                TargetAreaId = areaUid ?? "",
                TriggeringPlayerId = winnerPlayerId,
            });
        }

        /// <summary>
        /// 【P3·"被潜伏/翻面时"】触发（OnLatent）：本卡**翻面为暗藏者**时广播（`CardInstance.SetCovert(true)`）。
        /// 反方向（暗藏→正面）走既有 `UncoverTrigger`；本方法由 `ZoneManager.ResolveFaceDownFlip` 调用。
        /// 触发语义＝**自身**：只有被潜伏的那张卡自己的 `OnLatent` 效果会被收集（与进场/现身同款）。
        /// 覆盖 JC054 蒙古死亡蠕虫「潜伏强制触发：对本地区其他角色各 1 点伤害」。
        /// </summary>
        public void OnLatent(CardInstance card, int controllerId, string areaDetailId)
        {
            if (card == null) return;
            _bus.Emit(GameEvent.OnLatent, new TriggerContext
            {
                SourceCard = card,
                ContextCard = null,
                TargetAreaId = areaDetailId ?? "",
                TriggeringPlayerId = controllerId,
                SourceZoneAtTrigger = card.CurrentZone,
                SourceAreaAtTrigger = areaDetailId ?? "",
            });
        }

        /// <summary>
        /// 【隐秘对抗·用户 2026-10-31】**一次隐秘对抗分出胜者**时广播（`OnSecretDuelWon`）。
        /// 触点＝`EffectEngine` 的 `SecretDuel` 动词：**奖励（放标记）已落地**、**展示牌回底之前**。
        /// 按 D1 约定此处不填 `SourceCard`（收集阶段按"在场卡"各自注入）；只带胜者玩家，
        /// 供条件谓词 `SecretDuelWinnerIsSelf` 判定。**平手 / 对抗未发生 ⇒ 不调用本方法**。
        /// </summary>
        public void SecretDuelWon(int winnerPlayerId, System.Collections.Generic.List<CardInstance> shownCards = null,
            bool isFirstWinThisTurn = false)
        {
            if (winnerPlayerId <= 0) return;
            _bus.Emit(GameEvent.OnSecretDuelWon, new TriggerContext
            {
                SourceCard = null,
                ContextCard = null,
                TargetAreaId = "",
                TriggeringPlayerId = winnerPlayerId,
                SecretDuelShown = shownCards,
                IsFirstSecretDuelWinThisTurn = isFirstWinThisTurn,
            });
        }

        /// <summary>
        /// 【隐秘对抗·用户 2026-10-31】**一次隐秘对抗结束**时广播（`OnSecretDuelEnded`，**含平手**）。
        /// 触点＝`EffectEngine` 的 `SecretDuel` 动词：奖励已落地、**展示牌已回牌库底之后**。
        /// `winnerPlayerId &lt;= 0` ⇒ 平手（`TriggeringPlayerId = -1`）。
        ///
        /// 【隐秘对抗·2026-11-10 用户口径·顺序订正】此前本事件在**回底之前**广播（规则书 12.4 的
        /// "回底位置低于同次对抗产生的触发"）。用户明确：「隐秘对抗结束后**卡回到卡组**的场合解开原子锁，
        /// 效果进入排序窗口」——即回底是**规则的收尾动作**，必须先做完再广播。
        /// 差别落在**收集那一刻**读到的来源卡状态（本管线是"先收集、后结算"）：生效区判定、
        /// `HasLegalTargetsForTrigger` 的候选枚举、以及将来"若此卡在牌库…"类谓词，反序都会按
        /// "还在手牌"求值，与"牌已归位"的实际时点不符。
        /// 现顺序：奖励 → 广播 Won（不变，见下）→ 回底 → 广播 Ended（带参与者）。
        ///
        /// <paramref name="shownCards"/>＝本次两张展示牌（`TriggerContext.SecretDuelShown`）：
        /// 收集侧据此**只扫这两张**——「隐秘：」段只对本卡参与的对抗成立（见 `TriggerContext` 注释）。
        /// 传 `null` 或空名单时没有「隐秘」段候选。
        /// </summary>
        public void SecretDuelEnded(int winnerPlayerId, System.Collections.Generic.List<CardInstance> shownCards = null)
            => SecretDuelEnded(winnerPlayerId, shownCards, null);

        internal void SecretDuelEnded(int winnerPlayerId, System.Collections.Generic.List<CardInstance> shownCards,
            SecretDuelReturn pending)
        {
            _bus.Emit(GameEvent.OnSecretDuelEnded, new TriggerContext
            {
                SourceCard = null,
                ContextCard = null,
                TargetAreaId = "",
                TriggeringPlayerId = winnerPlayerId > 0 ? winnerPlayerId : TriggerContext.NoPlayer,
                SecretDuelShown = shownCards,
                DuelShownReturn = pending,
            });
        }

        internal void SecretDuelEndingBeforeShownReturn(int winnerPlayerId,
            System.Collections.Generic.List<CardInstance> shownCards, SecretDuelReturn pending)
        {
            _bus.Emit(GameEvent.OnSecretDuelEndingBeforeShownReturn, new TriggerContext
            {
                TriggeringPlayerId = winnerPlayerId > 0 ? winnerPlayerId : TriggerContext.NoPlayer,
                SecretDuelShown = shownCards,
                DuelShownReturn = pending,
            });
        }

        public void FirstSecretDuelEnded(int playerId, CardInstance shown)
        {
            if (shown?.CurrentZone != CardZone.Deck) return;
            _bus.Emit(GameEvent.OnFirstSecretDuelEnded, new TriggerContext
            {
                ContextCard = shown,
                TriggeringPlayerId = playerId,
            });
        }

        /// <summary>
        /// 【P3】势力对抗结束触发（OnPowerCombatEnded）：**每次势力对抗结算完毕**广播（含平局）。
        /// 供【声望】响应：条件谓词 `RenownMajorityInSameArea` 按该地区双方"声望角色"数量比较，
        /// 由较多的一方在该地区放置一个势力标记（多个声望角色也只放 1 枚，去重与威名同款、各自分桶）。
        /// 与 `OnCombatWon` 的区别：本时机不要求"分出胜者"，`TriggeringPlayerId` 传 0（无胜者语义）。
        ///
        /// 【2026-09 用户口径·声望改触发（第二轮）】触发点＝`TurnManager` **每次势力对抗结算完毕**都调用一次
        /// （JC067「本地区额外进行一次势力对抗」追加的那次**同样触发**）。本方法**不自带**幂等守卫——
        /// 同一次势力对抗内多个声望角色只放 1 枚，由"广播窗口去重"负责（下方开启窗口 + `PlaceToken` 查桶）。
        /// </summary>
        public void PowerCombatEnded(string areaUid)
        {
            if (string.IsNullOrEmpty(areaUid)) return;
            // 放置去重·广播窗口：Emit 前开启【声望】窗口（只清该标签的桶）
            // ⇒ 同一方多个声望角色在本次广播内只落地 1 枚；下一次广播（下一次势力对抗）重新开启 ⇒ 再放 1 枚。
            EE.BeginPlacementDedupWindow(PlacementDedupTags.Renown);

            _bus.Emit(GameEvent.OnPowerCombatEnded, new TriggerContext
            {
                SourceCard = null,
                ContextCard = null,
                TargetAreaId = areaUid ?? "",
                TriggeringPlayerId = 0,   // 无胜者语义：声望不依赖对抗胜负
            });
        }



        /// <summary>
        /// 回合开始/准备步骤触发（OnTurnStarted）：准备阶段为双方共有步骤，
        /// 不归属单一回合玩家，故 TriggeringPlayerId 置 NoPlayer(-1)，
        /// 由每张持续/触发卡的 EffectData 按各自 source.ControllerId 自行判定"对手"。
        /// 对应 TriggerRegistry.EventToTiming 中 OnTurnStarted → OnTurnStarted 的映射。
        /// </summary>
        public void OnTurnStarted()
        {
            _bus.Emit(GameEvent.OnTurnStarted, new TriggerContext
            {
                SourceCard = null,
                ContextCard = null,
                TargetAreaId = null,
                TriggeringPlayerId = TriggerContext.NoPlayer,
            });
        }

        // ==================== P1：补齐"已登记但无发点"的时机 ====================
        // 以下 6 个事件在 TriggerRegistry.EventToTiming 里早已登记，但历史上没有任何业务点 Emit，
        // 导致"死亡触发/赢取触发/抓牌触发/标志放置/场上移动/离场触发"类卡写了也不会触发。
        // 触点选择原则：放在**状态已改变之后、后续连带处理之前**，使触发看到的世界与规则描述一致。

        /// <summary>
        /// 死亡触发（OnCardDied）：**死亡行为发生时**广播——由 `CardManager.ResolveDeath` 在卡**离场之前**调用
        /// （伤害致死 / 消灭 / 牺牲三种原因走同一入口）。
        ///
        /// 【触发语义·关键】
        ///  · 触发条件"卡在场上（争夺区/附属区）"在广播这一刻天然成立 → 死亡触发的生效区判定**不需要**
        ///    任何"墓地区"声明，也不看卡此刻的所在区；
        ///  · **死亡与去向无关**：`zoneAtDeath` / `areaAtDeath` 只把"死亡那一刻的区域/地区"钉住，供"本地区"基准使用。
        ///    即使将来有替代效果让卡**不进入墓地**（回牌库/回手牌等），死亡触发照样成立——
        ///    绝不能用"卡在墓地"当死亡判据（死亡是**行为**，不是"从场上进墓地"这个动作）；
        ///  · 入堆叠与结算阶段**没有地区要求**（触发只看条件是否满足过）。
        /// </summary>
        /// <param name="zoneAtDeath">死亡那一刻来源卡所在的区域（一般为争夺区/附属区）。</param>
        /// <param name="areaAtDeath">死亡那一刻来源卡所在的地区 UID（"本地区"基准）。</param>
        public void OnCardDied(CardInstance card, int controllerId, CardZone zoneAtDeath = CardZone.AreaZone,
            string areaAtDeath = null, string lethalStrikeSourceUid = null, DeathEventVersion deathVersion = null,
            DeathBatchSnapshot deathBatchListeners = null)
        {
            if (card == null) return;
            _bus.Emit(GameEvent.OnCardDied, new TriggerContext
            {
                SourceCard = card,
                ContextCard = card,
                DeathVersion = deathVersion,
                // 【SYS-01 补项·2026-11-24】同批同时死亡的"离场前事实"（非批次路径为 null ⇒ 旧行为逐字不变）
                DeathBatchListeners = deathBatchListeners,
                // TargetAreaId 承载"事件发生的地区"：死亡触发下＝死亡时所处地区，
                // 亦供 PlaceToken 等"落点取来源地区"的动词兜底（死亡卡自身的 ZoneDetailId 已为 null）。
                TargetAreaId = areaAtDeath ?? "",
                TriggeringPlayerId = controllerId,
                SourceZoneAtTrigger = zoneAtDeath,
                SourceAreaAtTrigger = areaAtDeath ?? "",
                LethalStrikeSourceUid = lethalStrikeSourceUid,
            });
        }

        /// <summary>
        /// 【转生·2026-11-09 用户口径】进入墓地触发（OnEnterGraveyard）。
        ///
        /// 触点＝`ZoneManager.MoveToGraveyard`，那是**进墓地的唯一出口**：
        /// 消灭 / 牺牲 / 弃置 / 效果搬运 / 从牌库磨牌 全部经此 ⇒ 用户说的"**以任意形式**"天然成立，
        /// 不需要给每个动作单独打补丁（补丁式实现必然会漏掉一条路径，而且漏了不报错）。
        ///
        /// 与 `OnCardDied` / `OnDiscard` 的分工见 `EffectTiming.OnEnterGraveyard` 注释。
        /// 此刻卡**已在墓地**（`CurrentZone=Graveyard`、`ZoneDetailId=null`），
        /// 所以触发效果里读"自身所在地区"一定为空——需要地区的卡请用 `OnCardDied`。
        /// </summary>
        public void EnterGraveyard(CardInstance card, int ownerId, Script.Enums.CardZone fromZone,
            GraveyardEntryCause cause = GraveyardEntryCause.Unknown, bool byEffect = false,
            int originPlayerId = TriggerContext.NoPlayer, bool wasFamous = false)
        {
            if (card == null) return;
            _bus.Emit(GameEvent.OnEnterGraveyard, new TriggerContext
            {
                SourceCard = card,
                ContextCard = card,
                TriggeringPlayerId = ownerId,
                SourceZoneAtTrigger = card.CurrentZone,
                // 【传闻·2026-11-09】"进入前所在区"：传闻只认"从手牌或牌库进墓地"，
                // 而触发那一刻它必然已在墓地 ⇒ 必须由发点把来源区带进来（见 TriggerContext.PreviousZone）。
                PreviousZone = fromZone,
                // 【S04·2026-12-03】致因：传闻还要筛"是不是**效果造成**"（规则弃牌/PM 搬运不算）。
                GraveyardCause = cause,
                GraveyardByEffect = byEffect,
                GraveyardOriginPlayerId = originPlayerId,
                WasFamousBeforeGraveyardEntry = wasFamous,
                EnteredGraveyardByHostFlicker = fromZone == CardZone.AttachedZone
                    && EE?.IsAttachmentEnteringGraveyardFromFlicker(card) == true,
            });
        }

        /// <summary>
        /// 【CQ-F02·NP09】**同一次牌库入墓动作的批次触发**（`OnDeckCardsEnteredGraveyard`）。
        /// 一批 N 张牌从同一玩家牌库置入墓地时只广播一次，逐张 `OnEnterGraveyard`（传闻/转生）保持不变。
        /// </summary>
        public void DeckCardsEnteredGraveyard(int deckOwnerId, System.Collections.Generic.List<CardInstance> cards)
        {
            if (cards == null || cards.Count == 0) return;
            _bus.Emit(GameEvent.OnDeckCardsEnteredGraveyard, new TriggerContext
            {
                SourceCard = cards[0],
                ContextCard = cards[0],
                TriggeringPlayerId = deckOwnerId,
                SourceZoneAtTrigger = cards[0].CurrentZone,
                PreviousZone = CardZone.Deck,
                ExtraInt = cards.Count,
                BatchCards = new System.Collections.Generic.List<CardInstance>(cards),
            });
        }

        /// <summary>
        /// 【⑫ 离开墓地·2026-11-11 用户裁定"可以增加广播"】离开墓地触发（`OnLeaveGraveyard`）。
        ///
        /// 触点＝`ZoneManager.RemoveFromAllZones`：**所有区域移动的唯一出口**（进手牌/牌库/争夺区/
        /// 附属区/得分区/秘社区都要先经它把卡从源桶摘掉）。与 `EnterGraveyard` 之于 `MoveToGraveyard`
        /// 是同一思路——补丁式地在每个入口打点必然漏（漏了还不报错）。
        ///
        /// 时刻：由 `RemoveFromAllZones` 在**摘牌之前**调用 ⇒ 此刻 `card.CurrentZone` **仍是 `Graveyard`**
        /// （还没落位新区），所以触发效果里读"自身所在区"读到的就是墓地；去向区随
        /// `ExtraString` 带进去（`CardZone` 的枚举名），需要区分"去了手牌还是去了场上"的效果读它。
        ///
        /// 与 `OnCardLeft` 的分工：那个是"**场 → 非场**"（离场），本时机是"**墓地 → 任何区**"，
        /// 两者互不覆盖（一张卡从墓地回手牌，`OnCardLeft` 不会发）。
        /// </summary>
        public void LeaveGraveyard(CardInstance card, int ownerId, Script.Enums.CardZone toZone)
        {
            if (card == null) return;
            _bus.Emit(GameEvent.OnLeaveGraveyard, new TriggerContext
            {
                SourceCard = card,
                ContextCard = card,
                TriggeringPlayerId = ownerId,
                SourceZoneAtTrigger = card.CurrentZone,
                PreviousZone = card.CurrentZone,
                ExtraString = toZone.ToString(),
            });
        }

        /// <summary>
        /// 地区赢取触发（OnAreaWon）：**赢取地区流程的第1步**广播——"先手玩家获得行动权，双方玩家可以在        /// 具有行动权时发动快速行动"这个时机（用户口径 2026-10-21：广播就在第1步，且第1步结算完才会进入第2步）。
        ///
        /// 触点＝`AreaManager.TryStartAreaWin`：把 `StackEntry{Kind=AreaWon}` 入栈（该条目的优先权窗口就是第1步）
        /// **之后立刻**广播 ⇒ 收集到的"当你赢取本地区时…"触发入堆叠在该条目**之上**
        /// （`触发效果相关需求.txt` §一.1：赢取地区效果"永远在堆叠底部"）⇒ 触发先结算，之后才是
        /// 步骤2 计分 → 步骤3 区内卡归位 → 步骤4 换新地区。
        /// 此刻本地区仍注册在原 UID 下、区内卡也都在，"当你赢取本地区时…"的条件与目标都能正确取到。
        /// </summary>
        public void OnAreaWon(string areaUid, int winnerId)
        {
            _bus.Emit(GameEvent.OnAreaWon, new TriggerContext
            {
                SourceCard = null,      // 学 OnCombatWon：来源由收集阶段按"在场卡"各自注入
                ContextCard = null,
                TargetAreaId = areaUid ?? "",
                TriggeringPlayerId = winnerId,
                // 【触发语义】触发时刻区内卡仍在本地区；入堆叠/快照可能发生在其后 →
                // 用本字段把"触发时所在地区"钉住，保住"本地区"基准。
                SourceAreaAtTrigger = areaUid ?? "",
            });
        }

        public void OnTaskAreaWon(CardInstance task, int winnerId, int total)
        {
            _bus.Emit(GameEvent.OnTaskAreaWon, new TriggerContext
            {
                SourceCard = task,
                ContextCard = task,
                TargetAreaId = task.UID,
                TriggeringPlayerId = winnerId,
                SourceZoneAtTrigger = CardZone.ScoreZone,
                ExtraInt = total,
            });
        }

        public void OnCoreAbilityInvoked(CardInstance core, int playerId)
            => _bus.Emit(GameEvent.OnCoreAbilityInvoked, new TriggerContext
            {
                ContextCard = core,
                SourceCard = core,
                TriggeringPlayerId = playerId,
                SourceZoneAtTrigger = core.CurrentZone,
            });

        /// <summary>
        /// 抓牌触发（OnDraw）：**每"一批抓牌"只广播一次**（用户 2026-09 口径，替代原来的"逐张广播"）。
        /// ContextCard = 该批**第一张**抓到的牌（非空，供条件判定有个确定的对象）；TriggeringPlayerId = 抓牌玩家
        /// （供"当你抓牌时"条件 `TriggerBySelf` 判定）；ExtraInt = **本批抓到的张数**
        /// （供 JC080「X＝此次抓牌的数量」读取）。
        ///
        /// 批次边界＝**一次抽牌调用**（`TurnManager.DrawCardsForPlayer` / `DrawFromBottomForPlayer` 的一次调用，
        /// 例如"抓两张牌"＝一批 X=2，而不是两张各触发一次 X=1）。
        /// </summary>
        /// <summary>由效果直接现身后提供打出事实，供声明了该通道的旁听效果消费。</summary>
        public void OnPlayedByEffectReveal(CardInstance card)
        {
            _bus.Emit(GameEvent.OnCardPlayed, new TriggerContext
            {
                SourceCard = card,
                ContextCard = card,
                TriggeringPlayerId = card.ControllerId,
                PlayedByEffectReveal = true,
            });
        }

        /// <summary>简单卡行为广播的唯一入口；只有确实发生的行为由业务方调用。</summary>
        public void CardAction(GameEvent evt, CardInstance card, int causePlayerId = TriggerContext.NoPlayer)
        {
            if (card == null) return;
            _bus.Emit(evt, new TriggerContext
            {
                SourceCard = card, ContextCard = card,
                TriggeringPlayerId = causePlayerId, CausePlayerId = causePlayerId,
                EventWasFaceDown = card.IsCovert || card.IsPlanFaceDown,
                SourceZoneAtTrigger = card.CurrentZone,
                SourceAreaAtTrigger = card.ZoneDetailId, TargetAreaId = card.ZoneDetailId,
            });
        }

        public void OnDraw(CardInstance drawnCard, int playerId, int batchSize = 1, bool inDrawStep = false)
        {
            if (batchSize <= 0) return;   // 一张都没抓到（牌库耗尽判负）→ 不广播
            _bus.Emit(GameEvent.OnDraw, new TriggerContext
            {
                SourceCard = null,
                ContextCard = drawnCard,
                TargetAreaId = null,
                TriggeringPlayerId = playerId,
                ExtraInt = batchSize,
                // 【WM006④·2026-11-17】「在非抓牌步骤抓牌」的**阶段事实**：由调用方在广播那一刻传入
                // （`TurnManager` 两个抓牌收口都按 `CurrentPhase == StartDraw` 判定）。
                // 不在收集/结算时回读 `CurrentPhase`——那时阶段可能已推进。
                IsDrawStepDraw = inDrawStep,
            });
        }

        /// <summary>
        /// 弃牌触发（OnDiscard）：**一次弃牌动作只广播一次**（用户 2026-09 口径，与 `OnDraw` 同口径；
        /// 唯一出口 `TurnManager.DiscardCards`，其调用方已把"一批"收集齐后一次性弃掉）。
        /// ContextCard = 本批**第一张**被弃的牌；TriggeringPlayerId = **弃牌者**（供"每当敌方玩家弃牌时"判定）；
        /// ExtraInt = 本次弃牌动作的**总张数**（供"遏制X（X = 此次弃牌的数量）"读取）。
        /// 语义边界：回手/回牌库/结算入墓**都不是**弃牌，不广播。
        ///
        /// 【XQ010·2026-11-09 用户裁定】新增 <paramref name="causePlayerId"/>＝**致因玩家**
        /// （造成这次弃牌的效果控制者；`-1`＝无对手致因）。它进 `TriggerContext.CausePlayerId`
        /// 供谓词 `DiscardCausedByEnemy`（「对手的卡牌或能力令你弃掉」）判定——**不要**拿
        /// `TriggeringPlayerId` 代替：那个是弃牌者本人，恒等于卡主。
        /// </summary>
        public void OnDiscard(CardInstance card, int discarderId, int batchSize = 1, int causePlayerId = TriggerContext.NoPlayer,
            System.Collections.Generic.IReadOnlyList<CardInstance> discardedCards = null)
        {
            if (card == null) return;
            _bus.Emit(GameEvent.OnDiscard, new TriggerContext
            {
                SourceCard = card,
                ContextCard = card,
                TargetAreaId = "",
                TriggeringPlayerId = discarderId,
                CausePlayerId = causePlayerId,
                DiscardedCards = discardedCards,
                ExtraInt = batchSize,
                // 弃牌时该牌在手牌；入堆叠后不再看区（触发语义规则 2）
                SourceZoneAtTrigger = CardZone.Hand,
                SourceAreaAtTrigger = "",
            });
        }

        /// <summary>
        /// 【BQ 批4A·BQ030】结附落地触发（`OnAttached`）：在 `ZoneManager.AttachAndRegister` 完成 `AttachedTo` 绑定
        /// 并确认附属仍在 `AttachedZone` 后广播。`SourceCard`/`ContextCard`＝该附属，`AttachHost`＝宿主（结附地区为 null）。
        /// </summary>
        public void OnAttached(CardInstance attachment, CardInstance host, int controllerId, string areaUid)
        {
            if (attachment == null) return;
            _bus.Emit(GameEvent.OnAttached, new TriggerContext
            {
                SourceCard = attachment,
                ContextCard = attachment,
                AttachHost = host,
                TargetAreaId = areaUid ?? "",
                TriggeringPlayerId = controllerId,
                SourceZoneAtTrigger = CardZone.AttachedZone,
                SourceAreaAtTrigger = areaUid ?? "",
            });
        }

        /// <summary>
        /// 封印触发（OnSealed）：**封印动作发生时**广播（唯一出口 `TurnManager.SealCard`）。
        /// SourceCard/ContextCard = 封印卡自身；ExtraString = 宿主卡 UID（空=封印于地区）；TargetAreaId = 宿主所在地区。
        /// 语义边界：被封印卡"离场/地区赢取送库底"导致的封印解除**不是**本时机（那走 OnCardLeft/OnMove）。
        /// </summary>
        public void OnSealed(CardInstance sealingCard, CardInstance host, int sealerId, string areaUid, CardZone previousZone, bool wasSpirit)
        {
            if (sealingCard == null) return;
            _bus.Emit(GameEvent.OnSealed, new TriggerContext
            {
                SourceCard = sealingCard,
                ContextCard = sealingCard,
                TargetAreaId = areaUid ?? "",
                TriggeringPlayerId = sealerId,
                ExtraString = host?.UID ?? "",
                SealedHost = host,
                WasSpiritBeforeSeal = wasSpirit,
                // 【S06·2026-11-14】封印宿主的事件事实（UID＋此刻版本）：JC100/JC110 的"该角色"
                // 只认这个宿主，结算前复核；不符即失败，不回落来源、不重选新宿主。
                SealedHostRef = Script.Data.Effects.Contracts.LockedCardRef.Lock(
                    host, Script.Data.Effects.Contracts.LockPurpose.SealedHost, "OnSealed"),
                // 封印发生后封印卡已在封印区；触发条件在"封印动作成立"时满足（入堆叠后不再看区）
                SourceZoneAtTrigger = CardZone.SealedZone,
                PreviousZone = previousZone,
                SourceAreaAtTrigger = areaUid ?? "",
            });
        }

        /// <summary>
        /// 标志/指示物放置触发（OnMarkerPlaced）。
        /// ExtraString = 标志类型名（如"势力标志"/"时间标志"/"锁定标志"），ExtraInt = 本次数量，
        /// TriggeringPlayerId = 放置者（势力标志=获益方），TargetAreaId = 放置地区（卡上标志为空）。
        /// </summary>
        public void OnMarkerPlaced(string markerType, int amount, int playerId, string areaUid, CardInstance host = null,
            bool firstThisTurn = false, string suppressEffectKey = null, string placementSourceTag = null,
            int placementActorId = TriggerContext.NoPlayer)
        {
            _bus.Emit(GameEvent.OnMarkerPlaced, new TriggerContext
            {
                SourceCard = host,
                ContextCard = host,
                TargetAreaId = areaUid ?? "",
                TriggeringPlayerId = playerId,
                CausePlayerId = placementActorId,
                SourceZoneAtTrigger = host?.CurrentZone,
                ExtraString = markerType ?? "",
                PlacementSourceTag = placementSourceTag ?? "",
                IsFirstMarkerThisTurn = firstThisTurn,
                ExtraInt = amount,
                // 【NP40】"复制出的那一个标志不再触发它自己"（CQ023 FAQ）：只屏蔽一条效果，不是整条事件。
                SuppressEffectKey = suppressEffectKey,
            });
        }

        /// <summary>
        /// 场上移动触发（OnMove）：卡在场上移动（含**争夺区→争夺区**的机动/夺控）后广播。
        /// 与 `EnterTrigger` 的区别：EnterTrigger 只在"非场地区→争夺区"时发；OnMove 每次位置变更都发，
        /// 供"当此角色进入一个地区时"（机动也算）类效果使用。
        /// </summary>
        public void OnMove(CardInstance card, int controllerId, string toAreaDetailId, string fromAreaDetailId,
            CardZone? previousZone = null)
        {
            if (card == null) return;
            _bus.Emit(GameEvent.OnMove, new TriggerContext
            {
                SourceCard = card,
                ContextCard = card,
                TargetAreaId = toAreaDetailId ?? "",
                TriggeringPlayerId = controllerId,
                ExtraString = fromAreaDetailId ?? "",
                PreviousZone = previousZone,
                // 【触发语义】移动后来源在争夺区（新地区）——若移动过程中卡被效果消灭，触发仍应按"新地区"成立。
                SourceZoneAtTrigger = CardZone.AreaZone,
                SourceAreaAtTrigger = toAreaDetailId ?? "",
            });
        }

        /// <summary>
        /// 离场触发（OnCardLeft）：卡**非死亡**地离开场上（回手/回牌库底/进计分区等）后广播。
        /// ExtraString = 离开时所去的区域名（如 "Hand"/"Deck"/"ScoreZone"）。
        /// 【触发语义】发点在区域字段被改写**之前**：来源此刻仍在场上，"本地区"= 离开前所在地区。
        /// </summary>
        public void OnCardLeft(CardInstance card, int controllerId, string fromZoneName, string toZoneName,
            bool hasLeaveSnapshot = false, bool leftWasCharacter = false, bool leftWasCovert = false,
            System.Collections.Generic.Dictionary<string, int> leftCounters = null,
            System.Collections.Generic.List<LeftAttachedCardRef> leftAttachedBloodRefs = null)
        {
            if (card == null) return;
            var zoneAtTrigger = card.CurrentZone;
            _bus.Emit(GameEvent.OnCardLeft, new TriggerContext
            {
                SourceCard = card,
                ContextCard = card,
                TargetAreaId = card.ZoneDetailId ?? "",
                TriggeringPlayerId = controllerId,
                ExtraString = fromZoneName ?? "",
                SourceZoneAtTrigger = zoneAtTrigger,
                SourceAreaAtTrigger = card.ZoneDetailId ?? "",
                HasLeaveSnapshot = hasLeaveSnapshot,
                LeftWasCharacter = leftWasCharacter,
                LeftWasCovert = leftWasCovert,
                LeftControllerId = hasLeaveSnapshot ? controllerId : TriggerContext.NoPlayer,
                LeftCounters = leftCounters,
                LeftAttachedBloodRefs = leftAttachedBloodRefs,
            });
        }

        /// <summary>
        /// 【LC 批B5·2026-11-08】**受伤／受创伤触发**的唯一发点。
        ///
        /// 触点＝`CardManager.DealDamageToInstance` 在 `TakeDamage`/`TakeTrauma` **之后、死亡判定之前**立刻调用
        /// （用户 2026-11-07 口径：「所有分配伤害逻辑都包裹在原子锁内部……即使触发了效果，也会在效果原子锁
        /// 解除再推送」；`CombatManager`/`EffectEngine` 的群体伤害已用 `BeginTriggerBatch` 合并开窗，
        /// 故这里只收集、不在伤害循环中途弹窗）。
        ///
        /// 两条互斥：`isTrauma` 只发 `OnTrauma`（创伤不是伤害，规则书 §13.1），普通伤害只发 `OnDamaged`。
        /// `amount &lt;= 0`（治疗/空笔）不广播；被防止、被重定向前的那笔也不广播。
        /// `ExtraInt` = 本次点数 ⇒ `ValueExpr="事件数量"` 可取到"等量"；`SourceAreaAtTrigger` 钉住"本地区"基准
        /// （受伤卡可能同帧死亡离场，实时 `ZoneDetailId` 会变空）。
        /// </summary>
        public void OnDamagedOrTrauma(CardInstance card, int amount, bool isTrauma, int controllerId,
            CardZone zoneAtHit, string areaAtHit)
        {
            if (card == null || amount <= 0) return;
            _bus.Emit(isTrauma ? GameEvent.OnTrauma : GameEvent.OnDamaged, new TriggerContext
            {
                SourceCard = card,
                ContextCard = card,
                TargetAreaId = areaAtHit ?? "",
                TriggeringPlayerId = controllerId,
                ExtraInt = amount,
                ExtraString = isTrauma ? "创伤" : "伤害",
                SourceZoneAtTrigger = zoneAtHit,
                SourceAreaAtTrigger = areaAtHit ?? "",
            });
        }
    }
}
