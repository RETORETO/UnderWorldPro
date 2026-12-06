using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ023 巴塞罗那 —— 地区卡"赢取触发"效果。
    ///
    /// 卡文：赢取触发：每位玩家**选择并弃掉任意数量**的手牌，然后抓等量的牌。
    ///
    /// 实现与 DQ006 纽约同一通道：`Discard{"任意","每位玩家","自选","抓等量"}`
    /// （DQ023 的"选择"就是"自选"——默认选择方式本来就是弃牌者自己选，故参数相同）。
    ///  · 张数由玩家自己定（多选窗，`Kind.SelectHandCards`）；**0 张合法**，弃 0 抓 0；
    ///  · 抓牌数＝该玩家**实际弃掉的数量**；
    ///  · 逐位串行（先手优先），每位落地即推快照。
    /// </summary>
    public static class DQ023_basailuona_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ023_basailuona", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ023_A_WinTriggerDiscardAnyThenDraw",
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
                FaqNote = "赢取巴塞罗那：每位玩家选择并弃掉任意数量的手牌，然后抓等量的牌。",
            });
        }
    }
}
