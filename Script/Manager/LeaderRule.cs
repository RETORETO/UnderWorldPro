using System.Collections.Generic;
using Godot;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 【P4·词条规则】领袖（Leader）——用户 2026-09 给出的规则文本：
    ///  · 同一控制者在场上**至多 1 个**拥有【领袖】的角色；
    ///  · 一个领袖进场后若超出上限，**立刻**由该控制者选择其中一个（**含刚进场的那个**）**牺牲**：
    ///    该牺牲是**规则性结算**——**不入堆叠**、不可被响应（堆叠上已有的东西照常结算）；
    ///  · **进场触发照常生效**：进场触发在进场瞬间就已收集并等待结算，规则性牺牲不撤销它
    ///    （牺牲若消灭了刚进场的领袖，其进场触发仍会结算，只是目标可能已丢失）；
    ///  · 牺牲是"死亡"的一种（`CardManager.DeathCause.Sacrifice`），会照常广播死亡触发。
    ///
    /// 消费点：`ZoneManager.MoveToArea` 的进场触点（非场地区 → 争夺区）之后，经
    /// `ZoneManager.OnCardEnteredArea` 委托调用本类（装配见 `GameInitializer`）。
    /// 争夺区→争夺区的**普通机动**不重查（该控制者没新增名额）；但**夺控换边**（`TransferOwnership`
    /// 改了 `ControllerId`）必须重查——新控制者凭空多了一个领袖（2026-11-11 用户实测缺口）。
    ///
    /// 决策路径（三条路径语义相同；**调度与持锁**统一由 `RuleSacrificeScheduler` 负责）：
    ///  · **联机**：经 `IInputGateway` 下发 `ChoiceRequest.Kind.SelectTarget`（候选=全部领袖，强制选择），
    ///    回包后由调度器在**同一原子段内**复检并落地牺牲（越权/超时/取消一律按确定性兜底）；
    ///  · **无 UI / 无网关**（headless/测试）：确定性兜底——优先牺牲**最新进场**的那个，循环至只剩 1 个，
    ///    保证"至多 1 个领袖"这条不变量始终成立。
    ///  · **持锁**：选择前快照、请求等待、回包复检、牺牲、重复收敛与状态提交都在**同一个原子段**里
    ///    （`RuleSacrificeScheduler` 同步取得、`finally` 配对释放），不再是"只有等待期持锁"。
    /// </summary>
    public static class LeaderRule
    {
        /// <summary>词条名（关键字值）。</summary>
        public const string Keyword = "领袖";

        /// <summary>
        /// 是否为领袖：运行期授予（持续效果注册后）∪ **此刻成立的**卡面固有声明。
        ///
        /// 【NP42·2026-11-16】卡面那半边改用 `InherentKeywordRule.HasActiveInherentKeyword`
        /// （**读 `PrereqSpec`**）：旧写法直接读 `HasInherentKeyword`，它只看"声明过没有"，
        /// ⇒「【隐秘】领袖」（CQ037）在秘社没有【隐秘】标志时也照样占领袖名额、触发规则性牺牲。
        /// 这与 `HasActiveKeyword` 的修复同一根因，且 `InherentKeywordRule` 就是本项目"此刻是否提供
        /// 某固有关键词"的既有唯一判据（`FamousKeywordRule` 已在用），不另造第二套。
        /// 运行期授予那半边不变（`HasKeyword` 只查账本，账本本身由 `ReevaluatePrereqs` 按前提增删）。
        /// </summary>
        public static bool IsLeader(CardInstance card)
            => card != null
               && card.ExternalKeywordDenial?.Invoke(card, Keyword) != true
               && (card.HasKeyword(Keyword)
                   || InherentKeywordRule.HasActiveInherentKeyword(card, Keyword, EffectEngine.Instance));
        /// <summary>
        /// 某控制者**场上**（争夺区）**正面**的全部领袖，按"场上顺序"（先进场在前）返回。
        ///
        /// 【2026-09 用户口径】**"至多 1 个领袖"只统计正面在场的领袖**：
        ///  · 背面朝上的领袖（暗藏者）**不占领袖名额**——因此"1 个正面领袖 + N 个暗藏领袖"可以共存、不牺牲；
        ///  · 多个暗藏领袖也可同时在场（彼此都不计）；
        ///  · 暗藏领袖**翻为正面**（现身/被效果揭示）时才重新计入 → 由各自落点钩子再次调用本规则收敛
        ///    （见 `CardManager.RevealCard` 与 `ZoneManager.OnCardEnteredArea`）。
        /// 语义依据：暗藏者尚未"在场成立"（其持续/静止效果亦不生效，见 D27 与`CovertChanged` 装配钩子）。
        /// </summary>
        public static List<CardInstance> LeadersOnField(CardManager cm, int controllerId)
        {
            var list = new List<CardInstance>();
            var manager = cm ?? CardManager.Instance;
            if (manager == null || controllerId <= 0) return list;
            foreach (var c in manager.GetAllInstances())
            {
                if (c == null || c.IsDying) continue;
                if (c.CurrentZone != CardZone.AreaZone) continue;
                if (c.ControllerId != controllerId) continue;
                if (c.IsCovert) continue;          // 【2026-09】暗藏领袖不占领袖名额
                if (!IsLeader(c)) continue;
                list.Add(c);
            }
            return list;
        }

        /// <summary>
        /// 【进场消费点】一张卡进入争夺区后调用：若它是**正面**领袖且超出"同控制者至多 1 个"，
        /// 立刻让该控制者选一个牺牲（不入堆叠），直到只剩 1 个。
        ///
        /// ⚠ 只有**控制者**这一条约束（规则书 16.3.10）：双方各自 1 个领袖共处同一地区是**合法**的，
        /// 不要在这里加"同地区至多 1 个"之类的额外规则——那会误杀正常对局里的领袖。
        /// 敌方领袖之所以会进入本方候选，是因为"命令"类效果**夺控**后它的 `ControllerId` 变成了本方
        /// （见 `ZoneManager.MoveToArea` 的夺控补偿钩子），而不是因为"它站在我们的地区里"。
        ///
        /// 暗藏（背面）进场不触发（其不占领袖名额，见 `LeadersOnField`）。
        /// </summary>
        public static void EnforceOnEntry(CardInstance entered, CardManager cm, EffectEngine ee)
        {
            if (entered == null) return;
            if (entered.CurrentZone != CardZone.AreaZone) return;
            if (entered.ControllerId <= 0) return;
            if (entered.IsCovert) return;   // 【2026-09】暗藏者进场不占领袖名额 → 不做规则性牺牲
            if (!IsLeader(entered)) return;

            EnforceUntilOne(cm, ee, entered.ControllerId, entered);
        }

        /// <summary>
        /// 【SYS-01·2026-11-25】只登记"该控制者需要收敛领袖名额"，收敛本身交给
        /// `RuleSacrificeScheduler`（**唯一**调度器：原子段、单请求、逐轮重算、统一收尾）。
        ///
        /// 为什么不再在这里起异步链：旧实现只把"请求 + 回包等待"包在 `HoldDecisionAsync` 里，
        /// 回包后的复检／牺牲／重复收敛／快照都在**锁外**（用户报障「领袖不开锁」的直接原因），
        /// 而且它用 `BeginTriggerBatch` 冒充规则层持锁——那只延迟排序，既不挡对手行动，
        /// 也不打开死亡监听作用域。
        /// </summary>
        private static void EnforceUntilOne(CardManager cm, EffectEngine ee, int chooserId, CardInstance newest)
        {
            var manager = cm ?? CardManager.Instance;
            if (manager == null) return;
            // 提前打一条可读的日志（真正的候选重算在调度器里，此处不用它的结果做判断）
            var leaders = LeadersOnField(manager, chooserId);
            if (leaders.Count > 1)
                GD.Print($"[领袖] 玩家{chooserId} 领袖数 {leaders.Count} > 1 → 交给规则牺牲调度器收敛（不入堆叠）");
            RuleSacrificeScheduler.Request(RuleSacrificeKind.Leader, manager, ee, chooserId, newest);
        }
    }
}
