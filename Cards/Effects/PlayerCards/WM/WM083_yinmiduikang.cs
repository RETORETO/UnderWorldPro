using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM083 隐秘对抗 效果（事务卡 / 策略·隐秘对抗，费用 1，隐秘 +4）。
    /// 卡文：**隐秘：+4 非资产 行动：进行一次隐秘对抗。**
    ///
    /// 切句：
    ///  · 「隐秘：+4」＝**数据**，不是效果：`WM083_yinmiduikang.tres` 的 `SecretValue = 4`
    ///    （`PlayerCardData.SecretValue`，由 `SecretDuelRule.Score` 读入点数）。卡脚本**不得**再声明一条，
    ///    否则会重复加分；
    ///  · 「非资产」＝`KeywordEffects.NonAsset()`（建立"不可作为资产"的门禁）；
    ///  · 「行动：进行一次隐秘对抗」＝`OnSorceryCast` ＋ `PlayTiming.MainPhase` ＋ `SecretDuel`。
    ///
    /// ⚠ 这是 WM 包最简的一张：没有目标、没有条件、没有后续动作，适合当"注册链路是否接通"的探针。
    /// </summary>
    public static class WM083_yinmiduikang_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM083_yinmiduikang", Build);

        private static void Build(PlayerCardData data)
        {
            // ---- 关键词：非资产 ----
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "WM083_1_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ---- 行动：进行一次隐秘对抗 ----
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM083_2_SecretDuel",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,     // 卡文「行动」
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.SecretDuel },
                },
                Duration = "瞬时",
                CardText = "行动：进行一次隐秘对抗。",
                FaqNote = "本卡的「隐秘：+4」是**数据**（`SecretValue`），由隐秘对抗点数公式读取，不是一条效果。"
                        + "对抗奖励由胜者二选一（己方秘社 +【隐秘】／对手秘社 +【暴露】）。",
            });
        }
    }
}
