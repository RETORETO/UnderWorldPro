using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC028 刑讯 效果（事务卡，阴谋，费用 2；前缀「非资产」）。
    /// 卡文：**非资产 刑讯不能被响应。 行动：消灭目标暗藏者。**
    ///
    /// 实现（**零新原语**）：
    ///  · 「非资产」＝ `KeywordEffects.NonAsset()`。
    ///  · 「刑讯不能被响应」＝ `PlayTiming.NonResponsive`（不能以响应打出）。
    ///  · 「行动」（事务卡）＝ `OnSorceryCast`，打出目标＝暗藏者（`TargetRules=[Covert]`）。
    ///  · 「消灭目标暗藏者」＝ `Destroy{"目标"}`。
    /// </summary>
    public static class LC028_xingxun_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC028_xingxun", Build);

        private static void Build(PlayerCardData data)
        {
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "LC028_0_NonAsset";
            data.EffectDataList.Add(nonAsset);

            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Covert),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC028_1_DestroyTargetCovert",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.NonResponsive,   // "刑讯不能被响应"
                Target = new TargetSpec { Kind = TargetKind.Covert, NeedsSelection = true },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Destroy, Args = new Array<string> { "目标" } },
                },
                Duration = "瞬时",
                FaqNote = "不能以响应打出；只能消灭目标**暗藏者**（翻回正面的角色不再是暗藏者，目标若已翻面则结算时失效）。",
            });
        }
    }
}
