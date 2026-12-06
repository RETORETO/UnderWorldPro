using System.Collections.Generic;
using Godot;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 【2026-10-27·规则 2.6 / 17.5】**独有身份**的唯一性裁决。
    ///
    /// 规则文本（本作口径，用户 2026-10-27 确认）：
    ///  · **独有身份 = 牌名中的金色部分**（数据字段 `PlayerCardData.UniqueField`，非空即独有牌）；
    ///  · 同一玩家**不能长期**操控多个**同身份**的独有**角色或附属**（用户口径：角色 + 附属**全部**校验）；
    ///  · 出现复数时：① 先处理**应发动的进场触发**；② 再由该控制者**选择并牺牲**，直到只剩一个；
    ///    该处置是规则性结算——**不入堆叠、没有响应窗口、不需额外付费**，被牺牲者按 13.4.1 **视为死亡**
    ///    （`CardManager.DeathCause.Sacrifice`，照常广播死亡触发）；
    ///  · 选择自由度：可以保留**刚进场**的那张，也可以牺牲刚进场的那张；已发动的进场触发**不撤销**；
    ///  · **名额按控制者分别算**（用户 2026-10-27）：A 方场上该身份 1 张、B 方也能有 1 张，互不影响
    ///    （规则 2.6 原文＝"**同一玩家**不能长期操控多个同身份"，不是"全场只一张"）；
    ///  · **横置不让出名额；暗藏者不占名额**（2026-11-01 用户口径，与【领袖】完全一致）：
    ///    横置只是状态，身份不会消失 ⇒ 仍占名额；
    ///    但**背面朝上（暗藏）的独有卡不参与名额统计** ⇒ "1 张正面独有 + N 张暗藏同身份"可以共存、不牺牲；
    ///    暗藏者**翻正**（现身/被效果揭示）时才重新计入 → `CardManager.RevealCard` 的落点钩子再次调用本类收敛。
    ///
    /// 为什么暗藏必须排除：若把暗藏卡也算进候选，玩家会看到"自己看不见的暗藏牌"被列进牺牲候选，
    /// 既泄露信息又逼迫玩家牺牲一张尚未公开的独有牌——用户实测后要求与领袖同口径（领袖已排除暗藏）。
    ///
    /// 消费点（"场上成立"的全部落点，装配见 `GameInitializer`）：
    ///  · `ZoneManager.OnCardEnteredArea`（非场地区 → 争夺区，角色进场；时机在 `EnterTrigger` 之后）；
    ///  · `ZoneManager.OnAttachmentLanded`（附属结附/换宿主；**在 `EnterTrigger` 之后**，见该委托注释）；
    ///  · `CardManager.RevealCard`（暗藏者翻正：暗藏不占名额，翻正后才计入 ⇒ 必须在此收敛一次）；
    ///  · `ZoneManager.OnPostMove`的夺控通知（角色不重新进场，按新控制者重新统计名额）。
    ///
    /// 决策路径（与 `LeaderRule` 完全同款；调度与持锁统一由 `RuleSacrificeScheduler` 负责）：
    ///  · **联机**：经 `IInputGateway` 下发 `ChoiceRequest.Kind.SelectTarget`（强制选择），回包后由调度器在
    ///    **同一原子段内**复检并落地牺牲（取消/超时/越权按确定性兜底）；
    ///  · **无 UI / 无网关**（headless/测试）：确定性兜底——优先牺牲**最新进场**的那个，循环至只剩 1 个。
    /// </summary>
    public static class UniqueRule
    {
        /// <summary>
        /// 该卡的**独有身份**；返回 null ＝ 不是独有卡（或不是角色/附属，不参与本规则）。
        /// 判据：`UniqueField` 非空白 **且** 有效类别含「角色」或「附属」（含 `CharacterOrAttachment` 双类别卡）。
        /// 类别取**有效类别**（`EffectiveCategoryFlag`）：形态转换（JC027 成为角色）后按角色参与，
        /// 与 2.7「类别为角色的牌即为角色牌」同口径。
        /// </summary>
        public static string UniqueIdentity(CardInstance card)
        {
            var tmpl = card?.PlayerTemplate;
            if (tmpl == null) return null;
            string identity = tmpl.UniqueField;
            if (string.IsNullOrWhiteSpace(identity)) return null;
            var cat = card.EffectiveCategoryFlag;
            bool isCharOrAttachment = (cat & (CardCategory.Character | CardCategory.Attachment)) != 0;
            return isCharOrAttachment ? identity : null;
        }

        /// <summary>该卡是否"在场"（参与独有名额统计）：争夺区（正面角色）或附属区（含结附于秘社/地区/角色）。
        /// 手牌 / 牌库 / 墓地 / 堆叠 / 封印区 / 放逐区都不算在场。</summary>
        private static bool IsOnField(CardInstance c)
            => c != null && (c.CurrentZone == CardZone.AreaZone || c.CurrentZone == CardZone.AttachedZone);

        /// <summary>
        /// 某控制者**场上**同独有身份的全部卡（含横置、**不含暗藏**、含附属），按实例枚举顺序返回（先进场在前）。
        /// 跳过 `IsDying`（正在死亡的卡不再参与名额）；跳过 `IsCovert`（2026-11-01 用户口径，与领袖同款）。
        /// </summary>
        public static List<CardInstance> SameIdentityOnField(CardManager cm, int controllerId, string identity)
        {
            var list = new List<CardInstance>();
            var manager = cm ?? CardManager.Instance;
            if (manager == null || controllerId <= 0 || string.IsNullOrEmpty(identity)) return list;
            foreach (var c in manager.GetAllInstances())
            {
                if (c == null || c.IsDying) continue;
                if (!IsOnField(c)) continue;
                if (c.IsCovert) continue;                       // 暗藏者不占独有名额（与 LeaderRule 同口径）
                if (c.ControllerId != controllerId) continue;
                if (!string.Equals(UniqueIdentity(c), identity, System.StringComparison.Ordinal)) continue;
                list.Add(c);
            }
            return list;
        }

        /// <summary>
        /// 【落点钩子】一张卡"场上成立"（进场 / 结附 / 翻正）后调用：若该控制者场上同独有身份多于 1 张，
        /// 立刻让该控制者选一个牺牲（不入堆叠），直到只剩 1 个。
        /// </summary>
        public static void EnforceOnEntry(CardInstance entered, CardManager cm, EffectEngine ee)
        {
            if (entered == null) return;
            if (!IsOnField(entered)) return;
            if (entered.ControllerId <= 0) return;
            if (entered.IsCovert) return;   // 暗藏者不占名额 → 进场/翻背面不做规则性牺牲
            string identity = UniqueIdentity(entered);
            if (string.IsNullOrEmpty(identity)) return;
            EnforceInvariant(cm, ee, entered.ControllerId, identity, entered);
        }

        /// <summary>
        /// 【SYS-01·2026-11-25】该控制者场上出现的全部独有身份（按实例枚举顺序去重）。
        /// 供 `RuleSacrificeScheduler` **逐轮**重算"哪个身份还超限"——身份集合会随牺牲／夺控变化，
        /// 不能沿用请求时刻的那一个。
        /// </summary>
        public static List<string> IdentitiesOnField(CardManager cm, int controllerId)
        {
            var list = new List<string>();
            var manager = cm ?? CardManager.Instance;
            if (manager == null || controllerId <= 0) return list;
            foreach (var c in manager.GetAllInstances())
            {
                if (c == null || c.IsDying) continue;
                if (!IsOnField(c)) continue;
                if (c.IsCovert) continue;
                if (c.ControllerId != controllerId) continue;
                string identity = UniqueIdentity(c);
                if (string.IsNullOrEmpty(identity)) continue;
                if (!list.Contains(identity)) list.Add(identity);
            }
            return list;
        }

        /// <summary>
        /// 【SYS-01·2026-11-25】只登记"该控制者的这个身份需要收敛"，收敛本身交给
        /// `RuleSacrificeScheduler`：原子段覆盖复检／牺牲／重复收敛／状态提交，且与领袖／道途共用
        /// **一个**收敛循环（同一角色同时触发两类冲突时不会并发开两个窗）。
        /// 旧实现自己的 `_inEnforce` 防重入也随之退场——重入现在由调度器的会话闸门统一拦下。
        /// </summary>
        private static void EnforceInvariant(CardManager cm, EffectEngine ee, int controllerId,
            string identity, CardInstance newest)
        {
            var manager = cm ?? CardManager.Instance;
            if (manager == null) return;
            var same = SameIdentityOnField(manager, controllerId, identity);
            if (same.Count > 1)
                GD.Print($"[独有] 玩家{controllerId} 场上独有「{identity}」共 {same.Count} 张" +
                         "→ 交给规则牺牲调度器收敛（不入堆叠、规则性结算）");
            RuleSacrificeScheduler.Request(RuleSacrificeKind.Unique, manager, ee, controllerId, newest);
        }
    }
}
