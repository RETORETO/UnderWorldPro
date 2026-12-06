using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ006 纽约 —— 地区卡"赢取触发"效果。
    ///
    /// 卡文：赢取触发：每位玩家弃掉任意数量的手牌，然后抓等量的牌。
    ///
    /// 实现：`Discard{"任意","每位玩家","自选","抓等量"}`
    ///  · `Args[0]="任意"`：张数由玩家在**自己手牌的多选窗**里定（`Kind.SelectHandCards`）；
    ///  · `Args[3]="抓等量"`：按**每位玩家实际弃掉的数量**各自抓牌（不是固定值）；
    ///  · 顺序：玩家优先权（先手优先），逐位串行；每位弃+抓落地后推快照，后一位可见。
    ///  · **0 张合法**（用户 2026-11-02 口径）：弃 0 ⇒ 抓 0，不报错。
    /// </summary>
    public static class DQ006_niuyue_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ006_niuyue", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ006_A_WinTriggerDiscardAnyThenDraw",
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
                    new EffectAction
                    {
                        Verb = ActionVerb.Discard,
                        Args = new Array<string> { "任意", "每位玩家", "自选", "抓等量" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "赢取纽约：每位玩家弃掉任意数量的手牌（可以为 0 张），然后抓等量的牌。",
            });
        }
    }
}
