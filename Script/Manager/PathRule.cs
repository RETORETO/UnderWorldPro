using System.Collections.Generic;
using Godot;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 【P3·K25】「道途」唯一性（JC034 心兽之道「你只能操控至多一个道途」）。
    /// **用户 2026-09 口径**：与【领袖】**同一套处理**——场上存在多个道途时，**由该玩家选择一个牺牲**。
    ///
    /// 规则形状（与 `LeaderRule` 逐条对齐，便于维护者对照）：
    ///  · **至多 1 张**：同一控制者在**场上**（`AttachedZone`＝结附秘社/角色，或 `AreaZone`）的「道途」卡至多 1 张；
    ///  · 超出上限 → **立刻**由该控制者选择其中一个（**含刚进场的那张**）**牺牲**：
    ///    该牺牲是**规则性结算**——**不入堆叠**、不可被响应（堆叠上已有条目照常结算）；
    ///  · **进场触发照常生效**（规则性牺牲不撤销已收集的进场触发）；
    ///  · 牺牲是"死亡"的一种（`CardManager.DeathCause.Sacrifice`），**会广播死亡触发**（与 A1 一致）。
    ///  · **规则只在"印了该规则的卡在场"时生效**（读 `StaticKind.UniquePathAtMostOne` 标记）——
    ///    未印该规则的「道途」卡之间不互相限制。
    ///
    /// 决策路径（三条路径语义相同，与 `LeaderRule` 完全一致；调度与持锁统一由 `RuleSacrificeScheduler` 负责）：
    ///  · **联机**：`IInputGateway` 下发 `ChoiceRequest.Kind.SelectTarget`（强制选择），回包后由调度器在
    ///    **同一原子段内**复检并落地牺牲；
    ///  · **无 UI / 无网关**（headless/测试）：确定性兜底——优先牺牲**最新进场**的那张，循环至只剩 1 张。
    ///
    /// 消费点：`ZoneManager.OnPostMove`（任何区域变更之后；装配见 `GameInitializer`）。
    /// 只用"是否在场上 + 子类别是否为道途"过滤，故进场/移动/回场都会被覆盖。
    /// </summary>
    public static class PathRule
    {
        /// <summary>规则涉及的子类别名（卡库写法：`SubCategories = ["道途", …]`）。</summary>
        public const string SubCategory = "道途";

        /// <summary>是否「道途」：按"当前实际子类别"判定（模板固有 ∪ 运行期授予，与既有子类别口径一致）。</summary>
        public static bool IsPath(CardInstance card) => card != null && card.HasSubCategory(SubCategory);

        /// <summary>是否在**场上**（道途＝附属，通常结附于秘社 → `AttachedZone`；兼容 `AreaZone`）。</summary>
        private static bool IsOnField(CardInstance card)
            => card != null && (card.CurrentZone == CardZone.AttachedZone || card.CurrentZone == CardZone.AreaZone);

        /// <summary>某控制者**场上正面**的全部道途，按确定性顺序（`GetAllInstances` 顺序＝实例创建顺序）返回。
        /// 【2026-09 A60/A61】背面朝上的卡不提供其效果 ⇒ 暗藏道途**不占**"至多 1 个道途"名额（与领袖同口径）。</summary>
        public static List<CardInstance> PathsOnField(CardManager cm, int controllerId)
        {
            var list = new List<CardInstance>();
            var manager = cm ?? CardManager.Instance;
            if (manager == null || controllerId <= 0) return list;
            foreach (var c in manager.GetAllInstances())
            {
                if (c == null || c.IsDying) continue;
                if (c.ControllerId != controllerId) continue;
                if (!IsOnField(c)) continue;
                if (c.IsCovert) continue;
                if (!IsPath(c)) continue;
                list.Add(c);
            }
            return list;
        }

        /// <summary>该控制者场上的道途中，是否有卡声明了"至多一个道途"这条规则。</summary>
        private static bool RuleDeclared(List<CardInstance> paths, EffectEngine ee)
        {
            foreach (var p in paths)
                if (ee?.HasStaticFlag(p, StaticKind.UniquePathAtMostOne) == true) return true;
            return false;
        }

        /// <summary>
        /// 【SYS-01·2026-11-25】该控制者**此刻**是否受"至多一个道途"约束：场上至少有一张声明该规则的卡。
        /// 供 `RuleSacrificeScheduler` 逐轮重算（规则可能随声明卡离场而消失）。
        /// </summary>
        public static bool RuleDeclaredOnField(CardManager cm, EffectEngine ee, int controllerId)
            => RuleDeclared(PathsOnField(cm, controllerId), ee);

        /// <summary>
        /// 【移动消费点】一张卡进入/变更区域后调用：若它是「道途」且该控制者场上道途数超限（且有卡声明本规则），
        /// 则立刻让该控制者选一个牺牲（不入堆叠），直到只剩 1 张。
        /// </summary>
        public static void EnforceOnEntry(CardInstance moved, CardManager cm, EffectEngine ee)
        {
            if (moved == null) return;
            if (!IsOnField(moved)) return;
            if (moved.ControllerId <= 0) return;
            if (!IsPath(moved)) return;
            // 【2026-11-01 用户口径核对】暗藏道途不占名额：`PathsOnField` 已经跳过 `IsCovert`，
            // 这里再早退一次，保证"暗藏道途进场"不会被当成一次名额变化去询问牺牲。
            if (moved.IsCovert) return;
            EnforceInvariant(cm, ee, moved.ControllerId, moved);
        }

        /// <summary>
        /// 【SYS-01·2026-11-25】只登记"该控制者需要收敛道途名额"，收敛本身交给
        /// `RuleSacrificeScheduler`（唯一调度器）。旧实现在这里起自己的异步链，回包后的复检／牺牲／
        /// 重复收敛都在 `HoldDecisionAsync` 之外 ⇒ 牺牲落地瞬间已经不持锁，且与领袖／独有可能并发开窗。
        /// </summary>
        private static void EnforceInvariant(CardManager cm, EffectEngine ee, int controllerId, CardInstance newest)
        {
            var manager = cm ?? CardManager.Instance;
            if (manager == null) return;
            var paths = PathsOnField(manager, controllerId);
            if (paths.Count > 1 && RuleDeclared(paths, ee))
                GD.Print($"[道途] 玩家{controllerId} 场上道途数 {paths.Count} > 1 → 交给规则牺牲调度器收敛（不入堆叠）");
            RuleSacrificeScheduler.Request(RuleSacrificeKind.Path, manager, ee, controllerId, newest);
        }
    }
}
