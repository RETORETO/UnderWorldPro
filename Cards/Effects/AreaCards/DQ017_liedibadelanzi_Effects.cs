using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ017 劣地巴德兰兹 —— 地区卡"赢取触发"效果。
    ///
    /// 卡文：赢取触发：每位玩家**预测5**，然后**你**可以进行一次隐秘对抗。
    ///
    /// 实现：一条效果两个动作
    ///  · `Predict{"5","每位玩家"}` ⇒ 每位玩家各自检视自己牌库顶 5 张并分配置顶/置底（逐位**串行 await**，
    ///    否则两个分配窗会并发下发互相覆盖）；
    ///  · `SecretDuel` + `Optional=true` ⇒ 卡文的"你可以"是**动作级**可选（预测是强制的，只有隐秘对抗可放弃）。
    /// </summary>
    public static class DQ017_liedibadelanzi_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ017_liedibadelanzi", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ017_A_WinTriggerPredictThenDuel",
                Timing = EffectTiming.AreaWinTrigger,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.None,
                    MassMode = MassMode.Single,
                    NeedsSelection = false,
                },
                Actions = new Array<EffectAction>
                {
                    // 每位玩家各预测 5（强制）
                    new EffectAction
                    {
                        Verb = ActionVerb.Predict,
                        Args = new Array<string> { "5", "每位玩家" },
                    },
                    // 然后赢取者可以进行一次隐秘对抗（可选）
                    new EffectAction
                    {
                        Verb = ActionVerb.SecretDuel,
                        Optional = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "赢取劣地巴德兰兹：每位玩家各预测5，然后赢取者**可以**进行一次隐秘对抗。",
            });
        }
    }
}
