using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ090 淘汰弱者（事务，法术/死亡，方碑序列，费用 2，黑忠诚 1，死领域）。
    /// 卡文：
    ///   非资产
    ///   快速行动：消灭印刷费用小于或等于3的目标角色。
    ///   神秘学博弈2。（手牌行动2，从你手中弃掉此牌：进行一次隐秘对抗。）
    /// </summary>
    public static class BQ090_taotairuozhe_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ090_taotairuozhe", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ090_1_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ② 快速行动：消灭印刷费用小于或等于3的目标角色
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ090_2_QuickDestroyCostAtMost3",
                CardText = "快速行动：消灭印刷费用小于或等于3的目标角色。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,
                Forced = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    AllAreas = true,
                    CanTargetSelf = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.CostAtMost },
                    Param = "3",
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Destroy,
                        Args = new Array<string> { "目标" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "不限敌我与地区，指定印刷费用 ≤ 3 的正面角色并将其消灭（印刷费用 ≥ 4 的角色不可指定；不命中暗藏者）。",
            });

            // ③ 神秘学博弈2
            data.EffectDataList.Add(KeywordEffects.MysticGambit(
                cost: 2,
                effectId: "BQ090_3_MysticGambit2"));
        }
    }
}
