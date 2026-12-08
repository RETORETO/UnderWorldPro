using Godot.Collections;
using Script.Data.Effects;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ043_fanrongzheyisenhade_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ043_fanrongzheyisenhade", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ043_1_SearchTaskToTop",
                Timing = EffectTiming.EnterTrigger,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Search, Args = new Array<string> { "类别:任务", "牌库顶", "展示" } },
                },
                CardText = "进场触发：从你的牌库中寻找一张任务牌，洗牌后展示该牌并将其置于你的牌库顶。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ043_2_TaskWinDrawAndRenown",
                Timing = EffectTiming.OnTaskAreaWon,
                Condition = new EffectCondition { Predicate = "TriggerBySelf" },
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                    new() { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "名誉点", "1", "己方秘社" } },
                },
                CardText = "触发：当你赢得一个任务地区时，抓一张牌，并获得1【名誉点】。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ043_3_CoreSpawnTentacle",
                Timing = EffectTiming.CoreAbility,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.GenerateToken, Args = new Array<string> { "TK010_chushou", "1", "随机地区" } },
                },
                CardText = "【核心】在随机地区生成一个触手指示物角色。",
            });
        });
    }
}
