using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC021 称职的保镖 效果（角色 / 人类·保镖，费用 1，防 1）。
    /// 卡文：**公开 护卫1**
    ///
    /// 实现（**纯关键词，零新原语**）：
    ///  · 「公开」＝ `KeywordEffects.Public()`（`Keyword="公开"`，由相应门禁消费）。
    ///  · 「护卫1」＝ `KeywordEffects.Guard(1)`（属性通道 `Attribute:护卫`，由
    ///    `CombatManager.GuardNeeds` 收集、`GuardAllocationRule` 判定、`OnlineStrengthWindow` 渲染）。
    ///
    /// ⚠ 护卫的四条口径见《原语需求-LC》§8.1：保护型 / **只约束伤害**（创伤无视护卫）/
    ///   创伤不计入填满 / **横置仍生效**。
    /// </summary>
    public static class LC021_chenzhidebaobiao_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC021_chenzhidebaobiao", Build);

        private static void Build(PlayerCardData data)
        {
            var pub = KeywordEffects.Public();
            pub.EffectId = "LC021_0_Public";
            data.EffectDataList.Add(pub);

            var guard = KeywordEffects.Guard(1);
            guard.EffectId = "LC021_1_Guard1";
            data.EffectDataList.Add(guard);
        }
    }
}
