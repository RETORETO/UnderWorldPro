using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ020 夜巡（事务，战术，猎魔人，费用 1，绿忠诚 1）。
    /// 卡文：
    ///   【暴露】非资产
    ///   快速行动：将目标本方暗藏者移动到相邻地区，抓一张牌。
    ///   神秘学博弈2。（手牌行动2，从你手中弃掉此牌：进行一次隐秘对抗。）
    /// </summary>
    public static class BQ020_yexun_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ020_yexun", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【暴露】非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ020_1_NonAssetIfExposed";
            nonAsset.CardText = "【暴露】非资产";
            nonAsset.ContinuousPrereq = "本方秘社有【暴露】标志";
            nonAsset.PrereqSpec = new ContinuousPrereqSpec
            {
                Kind = PrereqKind.CouncilMark,
                Param = CouncilMarks.Exposed,
                Amount = 1,
            };
            nonAsset.FaqNote = "本方秘社上有【暴露】标志时本卡才具有「非资产」；无【暴露】时可用于建立资产。";
            data.EffectDataList.Add(nonAsset);

            // ② 快速行动：将目标本方暗藏者移动到相邻地区，抓一张牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ020_2_QuickMoveCovertAdjacentAndDraw",
                CardText = "快速行动：将目标本方暗藏者移动到相邻地区，抓一张牌。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,
                Forced = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Covert,
                    NeedsSelection = true,
                    AllAreas = true,
                    CanTargetSelf = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Move,
                        Args = new Array<string> { "目标", "选择相邻地区", "强制" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "1" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "目标限定为全场任意地区的本方暗藏者（不能选敌方暗藏者或正面角色）；结算时强制择一相邻地区移动之，并抓 1 张牌（目标丢失时整条事务卡失效入墓）。",
            });

            // ③ 神秘学博弈2
            data.EffectDataList.Add(KeywordEffects.MysticGambit(
                cost: 2,
                effectId: "BQ020_3_MysticGambit2"));
        }
    }
}
