using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ074 病理探究（事务，研究，圣贤，费用 3，蓝忠诚 1）。
    /// 卡文：
    ///   【暴露】非资产
    ///   行动：抓三张牌，然后从你的手中弃一张牌。
    ///   神秘学博弈2。（手牌行动2，从你手中弃掉此牌：进行一次隐秘对抗。）
    /// </summary>
    public static class BQ074_binglitanjiu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ074_binglitanjiu", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【暴露】非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ074_1_NonAssetIfExposed";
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

            // ② 行动：抓三张牌，然后从你的手中弃一张牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ074_2_Draw3ThenDiscard1",
                CardText = "行动：抓三张牌，然后从你的手中弃一张牌。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                Forced = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "3" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Discard,
                        Args = new Array<string> { "1", "自己", "自选" },
                        ThenDependent = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "先抓三张牌，然后由施术者自选弃置一张手牌（含「然后」语义，若抓牌未生效则不执行后续弃牌）。",
            });

            // ③ 神秘学博弈2
            data.EffectDataList.Add(KeywordEffects.MysticGambit(
                cost: 2,
                effectId: "BQ074_3_MysticGambit2"));
        }
    }
}
