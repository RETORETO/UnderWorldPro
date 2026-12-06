using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ022 暗夜游掠者 效果（角色 / 吸血鬼，费用 2，颜色 黑，领域 死，战力 2）。
    /// 卡文：**进场触发：若有敌方玩家的手牌数量少于或等于三张，则在本地区上放置一个本方势力标志。**
    ///
    /// 实现（零新原语）：
    ///  · 条件＝`Predicate="OpponentHandLe3"`（既有谓词：敌方手牌 ≤3；**在结算时实时求值**，
    ///    进场后对手可能因响应而改变手牌数，故不能提前快照）；
    ///  · 「在本地区上放置一个本方势力标志」＝`PlaceToken{"势力标志","1"}`（缺省落点＝效果来源所在地区，
    ///    即本卡进场落点）。
    /// </summary>
    public static class JZ022_anyeyoulvezhe_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ022_anyeyoulvezhe", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ022_1_PlaceMarkerIfEnemyHandLow",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "OpponentHandLe3" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceToken,
                        Args = new Array<string> { "势力标志", "1" },
                    },
                },
                Duration = "瞬时",
                CardText = "进场触发：若有敌方玩家的手牌数量少于或等于三张，则在本地区上放置一个本方势力标志。",
                FaqNote = "条件按**结算时**对手手牌数判定（不是进场那一刻的快照）；不满足则整条效果不结算、不入堆叠。",
            });
        }
    }
}
