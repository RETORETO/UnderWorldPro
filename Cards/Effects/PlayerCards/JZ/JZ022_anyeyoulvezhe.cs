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
    ///  · `BranchPredicate="OpponentHandLe3"` 在结算时读取原触发席对手的当前手牌数。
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
                Condition = new EffectCondition { BranchPredicate = "OpponentHandLe3" },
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
                FaqNote = "进场时收集触发；结算时仅在原触发玩家的对手手牌不超过三张时放置势力标志。",
            });
        }
    }
}
