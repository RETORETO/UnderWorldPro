using Godot.Collections;
using Script.Data.Effects;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ044_yimiezheebeiniya_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ044_yimiezheebeiniya", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ044_1_OwnSacrificePayThenEnemySacrifice",
                Timing = EffectTiming.OnCardDied,
                Condition = new EffectCondition { Predicate = "TriggerBySelf&SacrificedCharacter" },
                OptionalPayCost = 3,
                OptionalPayCostCouncilMarker = CouncilMarks.Runaway,
                ConfirmPrompt = "无需支付费用。要让敌方玩家牺牲一个角色或附属吗？",
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.SacrificeChoice, Args = new Array<string> { "角色或附属", "对手", "任意" } },
                },
                CardText = "触发：当你牺牲一个角色时，你可以支付3，若你如此做，敌方玩家牺牲一个角色或附属。本方秘社上每有一个失控标志，你可以少支付1。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ044_2_CoreSacrificeDrawCurb",
                Timing = EffectTiming.CoreAbility,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.SacrificeChoice, Args = new Array<string> { "角色", "自己", "任意" } },
                    new() { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                    new() { Verb = ActionVerb.Curb, Args = new Array<string> { "1" } },
                },
                CardText = "【核心】牺牲一个角色，抓一张牌，遏制1。",
            });
        });
    }
}
