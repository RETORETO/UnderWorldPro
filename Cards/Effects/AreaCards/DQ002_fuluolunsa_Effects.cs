using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ002 佛罗伦萨 —— 地区卡"赢取触发"效果。
    ///
    /// 卡文：赢取触发：由赢取佛罗伦萨的玩家开始，每位玩家**可以**各将一个由其操控的暗藏者翻面，且不需支付其费用。
    /// FAQ：因佛罗伦萨的赢取能力翻面的暗藏者**无需满足其忠诚条件**。
    ///
    /// 实现：`EachPlayerPick`（通用"每位玩家各自挑一张自己的牌并处置"动词）
    ///  · `Args[0]="场上暗藏者"`：含潜伏后仍在地区附属区的双类别牌；
    ///  · `Args[1]="朝向:暗藏"`：只认**暗藏者**（`DeckSearchFilter` 的朝向字段）；
    ///  · `Args[2]="可以"`：每位玩家先被问"是否执行"，拒绝者什么都不做；
    ///  · `Args[3]="翻面"`：`CardManager.RevealCard`（**不支付费用、不校验忠诚**——效果驱动现身本来就不走打出流程）。
    ///
    /// 顺序口径（用户 2026-11-02 拍板）：按**玩家优先权（先手优先）**逐位询问；每位选定即落地并推快照，
    /// 后一位能看到前一位的选择。
    /// </summary>
    public static class DQ002_fuluolunsa_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ002_fuluolunsa", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ002_A_WinTriggerFreeUncover",
                Timing = EffectTiming.AreaWinTrigger,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.None,          // 候选由 EachPlayerPick 自己按"每位玩家 + 自己的暗藏者"枚举
                    MassMode = MassMode.Single,
                    NeedsSelection = false,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.EachPlayerPick,
                        Args = new Array<string> { "场上暗藏者", "朝向:暗藏", "可以", "翻面", "任意" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "赢取佛罗伦萨：每位玩家可以各将一个由其操控的暗藏者翻面（不需支付费用、不需满足忠诚）。",
            });
        }
    }
}
