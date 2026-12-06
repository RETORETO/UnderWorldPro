using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.TK
{
    /// <summary>
    /// TK006 仙灵斗士 效果（**指示物角色** `CategoryFlag = 33`，`Cost = -1`）。
    /// 卡文：**护卫1**
    ///
    /// 纯复用：`KeywordEffects.Guard(1)` —— 护卫是**属性通道**（`Attribute="护卫"`，不是关键词），
    /// 唯一判据 `GuardAllocationRule`，窗口读取 `CombatManager` 下发的 `GuardAmounts`。
    /// 四条既有口径（用户 2026-11-07 拍板）：①各自 N 点非合计 ②只约束战斗伤害（创伤可无视）
    /// ③创伤不算"填满" ④**横置仍生效**。
    /// </summary>
    public static class TK006_xianlingdoushi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("TK006_xianlingdoushi", Build);

        private static void Build(PlayerCardData data)
        {
            var guard = KeywordEffects.Guard(1);
            guard.EffectId = "TK006_1_Guard1";
            guard.CardText = "护卫1";
            guard.FaqNote = "对手分配战斗伤害时须先给本角色分满 1 点；横置期间仍然生效；创伤不算填满。";
            data.EffectDataList.Add(guard);
        }
    }
}
