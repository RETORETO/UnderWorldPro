using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using System;
using System.Collections.Generic;

namespace Script.Manager
{
    /// <summary>
    /// 地区能力统计的单一真相源（纯计算，无 Godot 节点依赖）。
    /// 规则：某玩家在本地区（AreaZone）的【未横置】角色/附属/暗藏者对应能力分别求和。
    ///   - 横置(IsTapped)的卡不提供任何能力（含先手加成），但仍可被战斗对抗分配伤害。
    ///   - 暗藏者(IsCovert)：调查=0、战斗=0、势力=1（+先手势力加成）；被横置同样归零。
    ///   - 先手加成：若当前先手玩家是该卡操控者(ControllerId)，加算对应先手能力。
    ///   - 仅角色(Character) / 附属(Attachment) / 暗藏者 参与统计（暗藏者即使模板类别不含这两类也参与）。
    ///
    /// 该规则同时被 CombatManager（对抗结算）与 AreaSlot（UI 常驻标签显示）复用，
    /// 避免"显示用统计"与"结算用统计"各写一份导致规则漂移。
    /// </summary>
    public static class AreaStatsCalculator
    {
        /// <summary>单卡在某对抗类型下的有效能力值（已含横置排除外的先手加成与暗藏者规则）。</summary>
        public static int ValueOf(CardInstance card, CombatManager.CombatType type, PlayerManager playerManager)
        {
            if (card == null) return 0;
            bool isFirst = playerManager != null && playerManager.IsFirstPlayer(card.ControllerId);

            if (card.IsCovert)
            {
                // 暗藏者：调查=0、战斗=0、势力=1（+先手势力）
                if (type == CombatManager.CombatType.Investigation) return 0;
                if (type == CombatManager.CombatType.Strength) return 0;
                // 【B-JC123-1】"失去所有［黑星］和［白星］能力图标"（JC123）对暗藏者同样成立：
                // 暗藏者的势力＝**规则给的那 1 点**（不在任何属性字段里，属性减法抹不到）⇒ 由独立标记归零。
                if (card.CovertPowerSuppressed) return 0;
                // 【2026-10】先手势力读**实例**总值（印刷 ＋ 授予的白星），不再只读模板
                return 1 + (isFirst ? card.FirstStrikePowerTotal : 0);
            }

            var tmpl = card.PlayerTemplate;
            if (tmpl == null) return 0;

            return type switch
            {
                // 【2026-10 用户口径·层级计算】**先手加成在层序（层0→7a→7b→7c→7d→7e）之后**加到
                // "用于本对抗的那条属性"上；三条基础属性各自独立（`CurrentX` 已**不再折入**印刷先手值）。
                // 本函数是**唯一加算点**：对抗结算（`CombatManager`）、卡面（`CardUI.ComputeDisplayed`）、
                // 地区合计（`AreaSlot`）全部走这里 ⇒ 显示与结算同口径。
                CombatManager.CombatType.Investigation => card.CurrentInvestigation
                    + (isFirst ? card.FirstStrikeInvestigationTotal : 0),
                CombatManager.CombatType.Strength => card.CurrentStrength
                    + (isFirst ? card.FirstStrikeStrengthTotal : 0),
                CombatManager.CombatType.Power => card.CurrentPower
                    + (isFirst ? card.FirstStrikePowerTotal : 0),
                _ => 0
            };
        }

        /// <summary>判断卡牌是否为参与地区能力统计的身份（角色/附属/暗藏者）。</summary>
        public static bool IsStatParticipant(CardInstance card)
        {
            if (card == null) return false;
            // 暗藏者即使模板类别不含角色/附属，也参与（按规则暗藏者提供势力）
            if (card.IsCovert) return true;
            var tmpl = card.PlayerTemplate;
            if (tmpl == null && card.EffectiveCategoryFlag == CardCategory.None) return false;
            // 【P3·K4】用**有效类别**（含实例级形态覆盖）：JC027"成为一个地精角色"后按角色参与统计
            var f = card.EffectiveCategoryFlag;
            // 角色(Character) 或 附属(Attachment)
            return (f & CardCategory.Character) != 0 || (f & CardCategory.Attachment) != 0;
        }

        /// <summary>【P3·K21】该卡本次是否被"地区级静止规则"排除出统计（JC023 范·弥尔顿
        /// 「所有本地区的**敌方**暗藏者不能参与势力对抗」）。
        /// 只影响**暗藏者**：正面角色/附属不受影响；"敌方"＝非静止规则来源卡的控制者（不对称，本方暗藏者照常参与）。
        /// 判定入口＝`EffectEngine.ExcludesCovertPower`（按卡**当前**所在地实时匹配地区）。
        /// 因暗藏者的调查/战斗本为 0，实际效果＝其势力贡献（1+先手势力）归零。</summary>
        private static bool IsExcludedByAreaStaticRule(CardInstance card, string areaUid)
            => card.IsCovert
            && EffectEngine.Instance?.ExcludesCovertPower(areaUid, card.ControllerId) == true;

        /// <summary>
        /// 【WM096·2026-12-01】"受此结附的角色**不能参与**调查、战斗和势力对抗"（琥珀囚笼）：
        /// 被锁宿主的**三项贡献全部为 0**（不是"少一项"）——卡文三项都列了。
        /// 判据＝`EffectEngine.IsHostLocked`（与移动禁止、行动能力禁止、参战判定**同一份**）。
        /// 只影响"参与对抗"，不改卡面数值 ⇒ 卡面仍显示本来的图标（如实反映"有值但不能用"）。
        /// </summary>
        private static bool IsExcludedByAttachmentLock(CardInstance card)
            => EffectEngine.Instance?.IsHostLocked(card) == true;

        /// <summary>
        /// 计算某玩家在本地区（指定 slotUid）的三项能力之和（调查/战斗/势力），含先手加成与暗藏者规则。
        /// 返回 (inv, bat, pow)。横置卡不计入；非参与身份（如地区卡、资产卡、议会卡）不计入。
        /// </summary>
        public static (int inv, int bat, int pow) GetAreaStats(
            ZoneManager zoneManager, PlayerManager playerManager, string slotUid, int playerId)
        {
            if (zoneManager == null) return default;
            return SumStats(zoneManager.GetAllCardsInAreaIncludingAttached(slotUid), playerManager, slotUid, playerId);
        }

        // Both labels describe the same instant. Resolve nested attachments only once,
        // while retaining the original per-seat exclusions and cross-area contributions.
        internal static void GetBothAreaStats(ZoneManager zoneManager, PlayerManager playerManager,
            string slotUid, out (int inv, int bat, int pow) first, out (int inv, int bat, int pow) second)
        {
            var cards = zoneManager.GetAllCardsInAreaIncludingAttached(slotUid);
            first = SumStats(cards, playerManager, slotUid, 1);
            second = SumStats(cards, playerManager, slotUid, 2);
        }

        private static (int inv, int bat, int pow) SumStats(List<CardInstance> cards,
            PlayerManager playerManager, string slotUid, int playerId)
        {
            int inv = 0, bat = 0, pow = 0;
            foreach (var card in cards)
            {
                if (card.ControllerId != playerId) continue;
                if (card.IsTapped) continue;                 // 横置不提供任何能力
                if (!IsStatParticipant(card)) continue;      // 仅角色/附属/暗藏者参与
                if (IsExcludedByAreaStaticRule(card, slotUid)) continue;   // 【P3·K21】敌方暗藏者被静止规则排除
                if (IsExcludedByAttachmentLock(card)) continue;            // 【WM096】受琥珀囚笼类结附 ⇒ 不参与三项对抗

                inv += ValueOf(card, CombatManager.CombatType.Investigation, playerManager);
                bat += ValueOf(card, CombatManager.CombatType.Strength, playerManager);
                pow += ValueOf(card, CombatManager.CombatType.Power, playerManager);
            }
            // 【WM079③·2026-11-30】跨地区参与：不在本地区、但卡文让它"参与本地区势力对抗"的来源卡
            pow += EffectEngine.Instance?.CrossAreaPowerContribution(slotUid, playerId) ?? 0;
            return (inv, bat, pow);
        }

        /// <summary>
        /// 计算某玩家在本地区某单一对抗类型的能力总和（供 CombatManager 结算调用）。
        /// 与 GetAreaStats 共用同一份规则，仅聚焦单类型。
        /// </summary>
        public static int SumPlayerValue(
            ZoneManager zoneManager, PlayerManager playerManager, string areaUid, int playerId,
            CombatManager.CombatType type, IReadOnlySet<string> countStrengthIcons = null)
        {
            if (zoneManager == null) return 0;
            int total = 0;
            foreach (var card in zoneManager.GetAllCardsInAreaIncludingAttached(areaUid))
            {
                if (card.ControllerId != playerId) continue;
                if (card.IsTapped) continue;            // 横置不提供任何能力
                if (IsExcludedByAreaStaticRule(card, areaUid)) continue;   // 【P3·K21】与 GetAreaStats 同一规则
                if (IsExcludedByAttachmentLock(card)) continue;            // 【WM096】与 GetAreaStats 同一规则
                total += ValueOf(card, type, playerManager);
                if (countStrengthIcons?.Contains(card.UID) == true)
                {
                    total += IconCountRule.CountOnCard(card, "黑刀");
                    if (playerManager?.IsFirstPlayer(playerId) == true)
                        total += IconCountRule.CountOnCard(card, "白刀");
                }
            }
            // 【WM079③·2026-11-30】势力对抗专用：把"不在本地区但参与本地区势力对抗"的来源卡势力值加进来
            // （调查/战斗对抗没有"跨地区参与"的卡文，故只在 Power 分支生效）。
            if (type == CombatManager.CombatType.Power)
                total += EffectEngine.Instance?.CrossAreaPowerContribution(areaUid, playerId) ?? 0;
            return total;
        }
    }
}
