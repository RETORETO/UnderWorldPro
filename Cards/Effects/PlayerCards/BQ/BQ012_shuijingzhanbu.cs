using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ012 水镜占卜（事务，法术/命运，帷幕守望，费用 2，黄，星领域）。
    /// 卡文：
    ///   行动：在本方秘社上放置一个卜卦标志。预测X，抓X张牌，X等于本方秘社上卜卦标志的数量。
    /// </summary>
    public static class BQ012_shuijingzhanbu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ012_shuijingzhanbu", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ012_1_DivinationPredictAndDraw",
                CardText = "行动：在本方秘社上放置一个卜卦标志。预测X，抓X张牌，X等于本方秘社上卜卦标志的数量。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                Forced = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ValueExpr = "计数:卡上标志:卜卦标志:己方秘社",
                ValueAtResolve = true,
                AllowZeroValue = true,
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "卜卦标志", "1", "己方秘社" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Predict,
                        Args = new Array<string> { "$X" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "$X" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "先在本方秘社放置 1 个「卜卦标志」，再实时重算 X（计入刚放下的标志）依次预测 X 并抓 X 张牌。",
            });
        }
    }
}
