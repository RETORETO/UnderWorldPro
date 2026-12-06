using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ014 心灵拓扑学（事务，法术/心灵，帷幕守望，费用 4，黄黄，心领域）。
    /// 卡文：
    ///   非资产
    ///   额外费用：本方秘社上每有一个【隐秘】，打出心灵拓扑学的费用就减少1。
    ///   行动：抓三张牌，然后将一张手牌封印在本方秘社上。
    /// </summary>
    public static class BQ014_xinlingtuopuxue_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ014_xinlingtuopuxue", Build);

        private static void Build(PlayerCardData data)
        {
            // 额外费用（动态减费）：本方秘社上每有一个【隐秘】，打出费用 -1（只减法力费，不免除忠诚需求）
            data.ExtraCost = new ExtraCostSpec
            {
                Kind = ExtraCostKind.DynamicDiscount,
                DiscountExpr = "计数:秘社标志:隐秘:自己",
                Mandatory = false,
            };

            // ① 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ014_1_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ② 行动：抓三张牌，然后将一张手牌封印在本方秘社上。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ014_2_DrawThreeThenSealHand",
                CardText = "行动：抓三张牌，然后将一张手牌封印在本方秘社上。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                Forced = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "3" },
                    },
                    // 「然后」从属段：前段抓三张未完整执行（如被禁抓或牌库不足）时跳过封印
                    new EffectAction
                    {
                        Verb = ActionVerb.Seal,
                        Args = new Array<string> { "手牌", "本方秘社" },
                        ThenDependent = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "动态减费只降低法力费用（最低 0），不免除黄×2 忠诚需求；抓 3 张后将一张手牌封印在本方秘社上。",
            });
        }
    }
}
