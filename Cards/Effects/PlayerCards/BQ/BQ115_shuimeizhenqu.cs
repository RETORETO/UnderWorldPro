using Godot.Collections;
using Script.Data.Effects;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ115_shuimeizhenqu_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ115_shuimeizhenqu", card =>
        {
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ115_2_NonAsset";
            card.EffectDataList.Add(nonAsset);
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ115_3_InvokeCoreAndOptionalMove",
                Timing = EffectTiming.EnterTrigger,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.InvokeCoreAbility },
                    new() { Verb = ActionVerb.Move, Args = new Array<string> { "本方核心角色" },
                        RequirePredicate = "OwnCoreIsInPlay", Optional = true },
                },
                CardText = "进场触发：发动一次【核心】能力。你可以将本方核心角色移动至本地区。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ115_4_ScoredCoreInvocationMayDraw",
                Timing = EffectTiming.ContinuousDirect,
                Scope = ZoneScope.ScoreZone,
                DirectKind = ContinuousDirectKind.CoreAbilityInvoked,
                Condition = new EffectCondition { Predicate = "TriggerBySelf", PredicateAtTriggerOnly = true },
                Target = new TargetSpec { NeedsSelection = false },
                DirectAskPrompt = "水没镇区：你发动了【核心】能力，要抓一张牌吗？",
                Actions = new Array<EffectAction> { new() { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } } },
                CardText = "持续：当你发动一次【核心】能力时，若水没镇区在本方计分区中，你可以抓一张牌。",
            });
        });
    }
}
