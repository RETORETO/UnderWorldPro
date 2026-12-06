using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ046 无名尸体 效果（角色，人类，中立，费用 0；防御力 0）。
    /// 卡文：**公开**
    ///       FAQ：◆防御力为 0 的角色成功进场立即死亡，除非场上有加防御力的持续能力。
    ///
    /// 实现（**零新原语**）：
    ///  · 「公开」＝ `KeywordEffects.Public()`（既有词条：该角色不能被**秘密派遣**为暗藏者）。
    ///    ⚠ `HasInherentKeyword` 只读 `EffectDataList`，没有"按卡面文本自动装载"⇒ 必须显式装载；
    ///    同时要显式给 `EffectId`（审计要求每条效果有唯一 id）。
    ///  · FAQ 那句不是效果：`防御力 = 0 ⇒ 进场即死` 由既有规则（`CardManager` 的防御力结算）负责，
    ///    场上有加防御力的持续能力时自然不死 ⇒ 本条不写任何动作。
    /// </summary>
    public static class XQ046_wumingshiti_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ046_wumingshiti", Build);

        private static void Build(PlayerCardData data)
        {
            var publicKw = KeywordEffects.Public();
            publicKw.EffectId = "XQ046_0_Public";
            data.EffectDataList.Add(publicKw);
        }
    }
}
