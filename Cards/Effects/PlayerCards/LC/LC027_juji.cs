using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC027 狙击 效果（事务卡，战术，费用 3；前缀「非资产」）。
    /// 卡文：**非资产 行动：对目标角色造成1点创伤。**
    ///
    /// 实现（「造成创伤」＝ 本批补的 `DealDamage` 创伤标记）：
    ///  · 「非资产」＝ `KeywordEffects.NonAsset()`。
    ///  · 「行动」（事务卡）＝ `OnSorceryCast` ＋ `PlayTiming.MainPhase`，打出目标＝角色（`TargetRules`）。
    ///  · 「造成1点创伤」＝ `DealDamage{"1","创伤"}`（`HasArg("创伤")` ⇒ `isTrauma:true`，创伤永久保留、不被"防止伤害"拦截）。
    /// </summary>
    public static class LC027_juji_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC027_juji", Build);

        private static void Build(PlayerCardData data)
        {
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "LC027_0_NonAsset";
            data.EffectDataList.Add(nonAsset);

            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC027_1_DealTraumaToTarget",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.DealDamage, Args = new Array<string> { "1", "创伤" } },
                },
                Duration = "瞬时",
                FaqNote = "对目标角色造成 1 点**创伤**（永久保留、与伤害并计死亡判定，不被灵体等『防止伤害』拦截）。",
            });
        }
    }
}
