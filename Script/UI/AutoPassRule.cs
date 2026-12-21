using System.Collections.Generic;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.UI
{
    /// <summary>
    /// 【2026-11-04】自动让过 / 智能让过的**纯判定规则**（不碰 Godot 节点，便于 headless 单测）。
    ///
    /// 两条功能的语义（用户口径）：
    ///  · **自动让过（直到 X）**：玩家点下后，只要**自己有行动权**就无条件上行一次让过，
    ///    直到流程**到达或越过**下拉框选中的阶段（或"游戏结束"）为止；再次点击取消。
    ///    判"到达"用的是 **（回合号, 步骤序）坐标**而不是阶段等值 —— 理由见 `HasReachedTarget`
    ///    （免让过步骤被服务端同帧跳过、规则跳过的对抗步骤都会让"等值"永远不成立）。
    ///  · **智能让过**：自己有行动权时，自己的栈顶条目、指定阶段之外、即将进入零属性对抗，
    ///    或没有任何可操作内容，均可让过。
    ///    "可操作内容"含三块：可发动的激活效果 / 快速行动、能打出的手牌、**还能做的基础行动**
    ///    （建立资产 / 派遣暗藏 —— 见 <see cref="HasBasicActionContent"/>：限自己的行动步骤 + 有次数 + 手上有牌）。
    ///
    /// 两者共同的硬红线（用户原话"**需要玩家选择的各种效果还是不能跳过的**"）：
    /// 本地有决策模态（选目标窗/多选窗/触发排序/提示窗）或服务端正在等本座位回包时，
    /// **绝不**上行让过 —— 判定统一放在 <see cref="IsBlocked"/>，调用方不各自为政。
    ///
    /// 本类只做"该不该让"，不发意图、不读节点；上行与节流由 `ArenaOl.TickAutoPass` 负责。
    /// </summary>
    public static class AutoPassRule
    {
        /// <summary>
        /// "直到**游戏结束**"的下拉项目标值。取一个与 <see cref="TurnManager.TurnPhase"/> 数值区间
        /// 不重叠的常量（TurnPhase 目前 0..12），避免将来新增阶段时撞值。
        /// </summary>
        public const int GameEndTarget = 1000;
        public const int DefaultTarget = (int)TurnManager.TurnPhase.EndPassTurn;

        /// <summary>目标是否为"一直让过到游戏结束"。</summary>
        public static bool IsGameEndTarget(int target) => target == GameEndTarget;

        /// <summary>
        /// 步骤在**一回合内的推进顺序**（0..11）。`Mulligan`（第 0 回合调度）不属于任何回合 ⇒ -1。
        ///
        /// 为什么不用 `TurnPhase` 的数值直接比：枚举里 `Mulligan` 排在末尾、且对抗步骤会**按地区重复**
        /// （势力对抗 → 下一地区的调查对抗 = 枚举值 8 → 6，往回跳）。所以"顺序"必须单独列一份，
        /// 这份表就是"用户心里的一步接一步"的顺序：重置→准备→抓牌→先手→后手→对抗前→调查→战斗→势力→结束→恢复→移交。
        /// </summary>
        public static int StepOrder(TurnManager.TurnPhase phase) => phase switch
        {
            TurnManager.TurnPhase.StartReset => 0,
            TurnManager.TurnPhase.StartPrepare => 1,
            TurnManager.TurnPhase.StartDraw => 2,
            TurnManager.TurnPhase.ActionFirst => 3,
            TurnManager.TurnPhase.ActionSecond => 4,
            TurnManager.TurnPhase.PreCombat => 5,
            TurnManager.TurnPhase.CombatInvestigation => 6,
            TurnManager.TurnPhase.CombatStrength => 7,
            TurnManager.TurnPhase.CombatPower => 8,
            TurnManager.TurnPhase.EndCleanup => 9,
            TurnManager.TurnPhase.EndRecover => 10,
            TurnManager.TurnPhase.EndPassTurn => 11,
            _ => -1,   // Mulligan / 未知
        };

        /// <summary>当前是否**正好**停在目标阶段（用于"在下拉所选的这一步点启用"时的提示，不做到达判定）。</summary>
        public static bool IsAtPhase(TurnManager.TurnPhase phase, int target)
            => !IsGameEndTarget(target) && (int)phase == target;

        /// <summary>
        /// 把"下拉所选阶段"翻译成**终点坐标**（回合号 + 步骤序）。
        ///
        /// 口径：用户选的是"**下一次**走到这一步就停"，所以
        ///  · 所选步骤还在本回合后面 ⇒ 终点＝本回合的它；
        ///  · 所选步骤本回合已经过去了（含"就是当前这一步"）⇒ 终点＝**下一回合**的它
        ///    （例：在「先手行动」点"直到重置步骤"，意思是跳过本回合剩下的，停在下一回合的重置）。
        /// </summary>
        public static (int Turn, int Order) ArmTarget(int currentTurn, TurnManager.TurnPhase currentPhase, int target)
        {
            int order = StepOrder((TurnManager.TurnPhase)target);
            int cur = StepOrder(currentPhase);
            if (cur < 0) return (currentTurn + 1, order);  // 调度步骤（第0回合）⇒ 目标是第 1 回合的该步
            return order <= cur ? (currentTurn + 1, order) : (currentTurn, order);
        }

        /// <summary>
        /// 是否**已到达或已越过**终点坐标。
        ///
        /// 【2026-11-06 修复·用户实测"到达步骤没有取消"】原先判的是 `(int)phase == target` 等值，
        /// 有两个必然漏判的洞：
        ///  ① **免让过步骤**（重置/恢复/移交先手，`TurnManager.IsAutoAdvanceStep`）由服务端在**同一帧内**
        ///     结算完就自动推进下一阶段，客户端快照根本观测不到那一帧 ⇒ 等值永远不成立，自动让过会一直让到回合结束；
        ///  ② **被规则跳过的步骤**（JC098「略过对抗」、无争夺区时 ActionSecond 直接跳 EndCleanup、某个地区
        ///     没有该种对抗）同样永远"没到达"。
        /// 改成坐标比较后，"越过"也算到达 —— 宁可早一步把操作权还给玩家，也不能让自动让过失控地一路让下去。
        /// </summary>
        public static bool HasReachedTarget(int currentTurn, TurnManager.TurnPhase currentPhase,
            int targetTurn, int targetOrder)
        {
            if (targetOrder < 0) return false;              // 未定位/未知步骤 ⇒ 不判到达
            int cur = StepOrder(currentPhase);
            if (cur < 0) return false;                      // 调度步骤不参与
            if (currentTurn != targetTurn) return currentTurn > targetTurn;
            return cur >= targetOrder;
        }

        /// <summary>
        /// 本地是否处于"不允许上行让过"的状态。任一为真是真：
        ///  · <paramref name="gameOver"/> —— 对局已结束（服务端拒绝一切新意图）；
        ///  · <paramref name="localModal"/> —— 本机有决策窗/提示窗在等玩家点选（这就是"不能跳过玩家选择"）；
        ///  · <paramref name="awaitingChoice"/> —— 服务端正等本座位回包（窗可能还没弹出来）。
        /// </summary>
        public static bool IsBlocked(bool gameOver, bool localModal, bool awaitingChoice)
            => gameOver || localModal || awaitingChoice;

        /// <summary>
        /// 自动让过：本轮是否应上行一次让过。
        /// 只看"有行动权 + 未到达/越过终点 + 未被阻塞"；**不看有没有可操作内容**（那是智能让过的语义，
        /// 用户在需求里明确要求自动让过是"有行动权就让过"）。
        /// </summary>
        public static bool ShouldAutoPass(int currentTurn, TurnManager.TurnPhase currentPhase,
            int targetTurn, int targetOrder, bool hasPriority, bool blocked, bool gameOver)
        {
            if (blocked || gameOver) return false;
            if (!hasPriority) return false;
            return !HasReachedTarget(currentTurn, currentPhase, targetTurn, targetOrder);
        }

        /// <summary>
        /// 智能让过：本轮是否应上行一次让过。
        ///
        /// 缺少合法性投影时，仅使用不依赖可操作内容的条件。
        /// </summary>
        public static bool ShouldSmartPass(bool hasPriority, bool blocked, bool gameOver,
            bool projectionAvailable, bool hasActivatableAbility, bool hasPlayableHandCard,
            bool hasBasicAction, TurnManager.TurnPhase phase = TurnManager.TurnPhase.ActionFirst,
            bool ownStackTop = false, bool advancesToEmptyContest = false, bool? passBeforeNextContest = null)
        {
            if (blocked || gameOver || !hasPriority) return false;
            if (ShouldPassByWindow(phase, ownStackTop, false)) return true;
            if (projectionAvailable && !hasActivatableAbility && !hasPlayableHandCard && !hasBasicAction)
                return true;
            if (passBeforeNextContest.HasValue) return passBeforeNextContest.Value;
            if (advancesToEmptyContest) return true;
            return false;
        }

        private static bool ShouldPassByWindow(TurnManager.TurnPhase phase, bool ownStackTop,
            bool advancesToEmptyContest)
            => ownStackTop || advancesToEmptyContest
                || (phase is not (TurnManager.TurnPhase.ActionFirst or TurnManager.TurnPhase.ActionSecond
                    or TurnManager.TurnPhase.PreCombat) && !TurnManager.IsCombatPhase(phase));

        /// <summary>
        /// 手上还有没有**基础行动**可做（建立资产 / 派遣暗藏）—— 智能让过的第三个可操作内容。
        ///
        /// 【2026-11-05 用户口径】两个基础行动算可操作内容：它们**不是**永远可做，各有三道门：
        ///  · 只能在自己的行动步骤（`CanEnterBasicActionMask`：自己的步 + 堆叠空 + 持行动权）；
        ///  · 各自有次数（本步骤各 1 次，用尽即不可做）；
        ///  · 必须从**手牌**出（手牌空 ⇒ 两个都做不了）。
        /// 额外的卡牌级门禁照权威实现走，不在这里另写一份：
        ///  · 建立资产：带【非资产】的卡不能用（`TurnManager.EstablishAsset` 同判据）；
        ///  · 派遣暗藏：`DeployCovertEligibility.IsEligible`（角色卡 / 无【公开】 / 未全局封锁）+ 至少 1 点费用。
        ///
        /// <paramref name="hasEstablishCharge"/> / <paramref name="hasCovertCharge"/> 由调用方给：
        /// 单机给 `PlayerManager.HasXxxCharge`，联机给快照投影态 `HasXxxChargeProjected`（服务端权威计数）。
        /// 缺管理器时返回 true（算不准 ⇒ 保守不让过）。
        /// </summary>
        public static bool HasBasicActionContent(IReadOnlyList<CardInstance> hand, int playerId,
            TurnManager tm, PlayerManager pm, bool hasEstablishCharge, bool hasCovertCharge,
            bool deployCovertBlocked)
        {
            if (tm == null || pm == null) return true;          // 算不准时机/费用 ⇒ 保守
            if (hand == null || hand.Count == 0) return false;   // 两个基础行动都要从手牌出
            if (!tm.CanEnterBasicActionMask(playerId)) return false;   // 只在自己的行动步骤

            bool canPayCovert = pm.GetAvailableMana(playerId) >= 1;   // 派遣暗藏基础费用 1（额外加价未知，取下限）
            foreach (var inst in hand)
            {
                if (inst == null || inst.IsHidden) continue;
                if (inst.PlayerTemplate == null) continue;

                // 建立资产：任何手牌都能作资产，除卡片自身声明【非资产】
                if (hasEstablishCharge && !inst.HasActiveKeyword("非资产")) return true;

                // 派遣暗藏：角色卡 + 无【公开】 + 未被全局封锁 + 付得起 1 点
                if (hasCovertCharge && canPayCovert && !deployCovertBlocked
                    && DeployCovertEligibility.IsEligible(inst)) return true;
            }
            return false;
        }

        /// <summary>
        /// 手牌里是否存在**可能打得出去**的卡（智能让过用）。
        ///
        /// 判定取向是**保守**（宁可判成"能打"、不要判成"不能打"）：漏判一次就会替玩家跳过一手能打的牌，
        /// 误判只会让本次不让过、玩家自己点一下，代价小得多。故这里只排除"确定打不出去"的：
        ///  · 印刷费用 &lt; 0（只能以特殊方式进场，见 `PlayCard` 门禁 4）；
        ///  · 卡文声明「不能正面打出」（`CannotBePlayedNormally`，XQ019/XQ035）；
        ///  · 角色且带【隐匿】（规则：不能从手牌付费正面打出）；
        ///  · 效果声明了「不可打出的阶段」（`PhaseGateRule`）；
        ///  · 可用费用 / 忠诚不足。
        ///
        /// 时机窗（三种都算"可能打得出"，取保守的宽口径）：
        ///  · 基础行动窗（`CanEnterBasicActionMask`：自己的行动步骤 + 堆叠空 + 持行动权）→ 常规牌；
        ///  · 堆叠非空的响应窗 → 响应牌；
        ///  · **任意持行动权时刻** → `CanPlayAsResponse()` 的牌（C 档：`PlayCard` 对含 Response 效果的事务卡
        ///    只校验优先权，不要求堆叠非空）。漏了这一条会在堆叠空时把 C 档卡误判成"打不出"⇒ 智能让过误让。
        /// 三者都不满足 ⇒ 手上什么都打不出（此时返回 false 是**确定**的，不是保守估计）。
        /// </summary>
        public static bool HandHasPlayableCandidate(IReadOnlyList<CardInstance> hand, int playerId,
            TurnManager tm, PlayerManager pm, System.Func<CardInstance, int> costMod = null,
            System.Func<CardInstance, int?> playManaQuote = null)
        {
            if (hand == null || hand.Count == 0) return false;
            // 没有权威投影/管理器 ⇒ 无法判断时机与费用，保守认为"可能有能打的牌"
            if (tm == null || pm == null) return true;

            bool basicWindow = tm.CanEnterBasicActionMask(playerId);
            bool hasPriority = tm.PriorityPlayerId == playerId;
            bool responseWindow = tm.StackManagerRef != null && !tm.StackManagerRef.IsEmpty;
            if (!basicWindow && !responseWindow && !hasPriority) return false;

            foreach (var inst in hand)
            {
                if (inst == null || inst.IsHidden) continue;
                var t = inst.PlayerTemplate;
                if (t == null) continue;
                if (t.Cost < 0) continue;
                if (t.CannotBePlayedNormally) continue;
                if ((t.CategoryFlag & CardCategory.Character) != 0 && inst.HasActiveKeyword("隐匿")) continue;
                if (PhaseGateRule.IsCardPlayExcluded(t, tm)) continue;

                // 时机：基础窗放行一切常规牌；否则只有 C 档（含 Response 效果）且**持行动权**才可能打出
                if (!basicWindow)
                {
                    if (!t.CanPlayAsResponse() && !tm.HasQuickPlayPermission(inst)) continue;
                    if (!hasPriority) continue;
                }

                int cost = playManaQuote?.Invoke(inst) ?? (t.Cost - (costMod != null ? costMod(inst) : 0));
                if (cost < 0) cost = 0;
                if (pm.GetAvailableMana(playerId) < cost) continue;
                if (!pm.CanPayLoyalty(playerId, t)) continue;

                return true;
            }
            return false;
        }
    }
}
