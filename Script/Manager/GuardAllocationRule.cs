using System.Collections.Generic;

namespace Script.Manager
{
    /// <summary>
    /// 【LC·护卫 N·2026-11-07】战斗对抗伤害分配的「护卫」约束 —— **唯一判据实现**。
    ///
    /// 规则口径（用户 2026-11-07 逐条拍板，原文见《原语需求-LC》§二「护卫 N」行）：
    ///  · **A 保护型**：对手分配战斗伤害时，必须先给「护卫 N」的卡分满 N 点，才能分给其他卡；
    ///    多个护卫卡＝**每个都分满各自 N 点**之后才轮到其他卡。
    ///  · **只约束「伤害」，不约束「创伤」**（用户原话："仅仅只有伤害需要优先填满护卫，创伤可以无视护卫分配"）。
    ///    所以本类只接收"已分配伤害"，调用方**绝不能**把创伤点数传进来凑数。
    ///  · **创伤划转出来的点数同样不计入**：护卫要的是"实打实的伤害"，
    ///    一张护卫2 的卡收到 1 点伤害 + 1 点创伤 **不算**填满。
    ///  · **横置的护卫照样生效**（用户口径"只要在争夺区就生效"）：与 `KillBonus`/`TraumaCapacity`
    ///    的「未横置＝参与战斗」口径**不同**，别把两套判据混起来复用。
    ///  · **不互锁**：护卫卡本身**永远可以被分配伤害**（哪怕已超出自己的 N），因此
    ///    "总伤害 < ΣN"时伤害全部落在护卫卡上、剩余流失，绝不会出现"谁都不能分"的死局。
    ///    ⇒ 进本判据的卡一律以"**合法承伤目标**"为前提（见 `CombatManager.GuardNeeds`），
    ///    不能承伤的护卫（无防御值的地区附属、暗藏者等）**不进集合**，否则会真的锁死。
    ///
    /// 判据形状选"uid 列表 + 两个字典"（而不是平行数组下标）：
    ///  · UI 侧天然是 `卡 → 已分配` 的字典；
    ///  · 服务端侧天然是 `OptionUids` 顺序 + 回包 `SelectedAmounts`；
    ///  · 纯函数、无状态，负例可以把任一条改坏而不影响别的判据。
    /// </summary>
    public static class GuardAllocationRule
    {
        /// <summary>
        /// 「护卫」是否已全部满足 ⇒ 此时**任何**合法承伤目标都可以继续加分。
        /// 没有护卫（`uids` 里全为 0 需求，或列表为空）⇒ 恒 true（旧行为逐字不变）。
        /// </summary>
        public static bool IsSatisfied(IReadOnlyList<string> uids,
                                       IReadOnlyDictionary<string, int> needs,
                                       IReadOnlyDictionary<string, int> damageAllocated)
        {
            if (uids == null || needs == null) return true;
            for (int i = 0; i < uids.Count; i++)
            {
                string uid = uids[i];
                if (string.IsNullOrEmpty(uid)) continue;
                if (!needs.TryGetValue(uid, out int need) || need <= 0) continue;
                int have = damageAllocated != null && damageAllocated.TryGetValue(uid, out int d) ? d : 0;
                if (have < need) return false;
            }
            return true;
        }

        /// <summary>
        /// 还能不能把**一点伤害**分给 <paramref name="targetUid"/>：
        ///  · 目标自己有护卫 ⇒ 恒可（护卫卡不设上限，这正是"不互锁"的来源）；
        ///  · 目标没有护卫 ⇒ 必须先让所有护卫卡填满。
        /// </summary>
        public static bool CanAssignDamage(IReadOnlyList<string> uids,
                                           IReadOnlyDictionary<string, int> needs,
                                           IReadOnlyDictionary<string, int> damageAllocated,
                                           string targetUid)
        {
            if (string.IsNullOrEmpty(targetUid)) return false;
            if (needs != null && needs.TryGetValue(targetUid, out int own) && own > 0) return true;
            return IsSatisfied(uids, needs, damageAllocated);
        }

        /// <summary>
        /// 还差多少点伤害才能"解除护卫"（UI 用它做提示文案）。已全部填满 ⇒ 0。
        /// </summary>
        public static int RemainingRequired(IReadOnlyList<string> uids,
                                            IReadOnlyDictionary<string, int> needs,
                                            IReadOnlyDictionary<string, int> damageAllocated)
        {
            if (uids == null || needs == null) return 0;
            int sum = 0;
            for (int i = 0; i < uids.Count; i++)
            {
                string uid = uids[i];
                if (string.IsNullOrEmpty(uid)) continue;
                if (!needs.TryGetValue(uid, out int need) || need <= 0) continue;
                int have = damageAllocated != null && damageAllocated.TryGetValue(uid, out int d) ? d : 0;
                if (have < need) sum += need - have;
            }
            return sum;
        }

        /// <summary>
        /// 服务端权威复检：返回 <c>null</c> ＝通过，否则返回拒绝理由（供日志）。
        ///
        /// 判据只有一条：**只要还有护卫卡没填满，任何非护卫卡的分配额就必须是 0**。
        /// 反过来说：「所有非护卫卡的分配都 &gt; 0」与「存在未填满的护卫」不能同时成立。
        /// 注意这里**不检查**"总点数是否分完"（那是窗口的 `ForceChoice` 语义，与创伤那边同一条纪律：
        /// 服务端只拦越界/违规，不拦"少分"）。
        /// </summary>
        public static string Validate(IReadOnlyList<string> uids,
                                      IReadOnlyDictionary<string, int> needs,
                                      IReadOnlyDictionary<string, int> damageAllocated)
        {
            if (uids == null || needs == null) return null;
            if (IsSatisfied(uids, needs, damageAllocated)) return null;

            for (int i = 0; i < uids.Count; i++)
            {
                string uid = uids[i];
                if (string.IsNullOrEmpty(uid)) continue;
                int have = damageAllocated != null && damageAllocated.TryGetValue(uid, out int d) ? d : 0;
                if (have <= 0) continue;
                if (needs.TryGetValue(uid, out int need) && need > 0) continue;   // 给护卫自己分 ⇒ 合法
                // 找到"非护卫却吃到了伤害"的那一张，把它和"还没填满的护卫"一起报出来
                int lacking = RemainingRequired(uids, needs, damageAllocated);
                return $"存在未填满的护卫（还差 {lacking} 点伤害），不得把伤害分给非护卫目标（{uid} 分了 {have} 点）";
            }
            return null;
        }
    }
}
