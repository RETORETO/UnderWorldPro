using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC022 退役军人 效果（角色 / 人类·老兵，费用 3，战力 1，防 1）。
    /// 卡文：**公开 护卫1**
    ///
    /// 实现（**纯关键词，零新原语**）：`Public()` ＋ `Guard(1)`，与 LC021 同构。
    /// </summary>
    public static class LC022_tuiyijunren_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC022_tuiyijunren", Build);

        private static void Build(PlayerCardData data)
        {
            var pub = KeywordEffects.Public();
            pub.EffectId = "LC022_0_Public";
            data.EffectDataList.Add(pub);

            var guard = KeywordEffects.Guard(1);
            guard.EffectId = "LC022_1_Guard1";
            data.EffectDataList.Add(guard);
        }
    }
}
