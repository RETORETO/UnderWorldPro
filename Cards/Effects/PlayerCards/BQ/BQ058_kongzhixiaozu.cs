using Godot.Collections;
using Script.Data.Effects;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ058_kongzhixiaozu_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ058_kongzhixiaozu", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ058_1_SearchRevealTaskToHand",
                Timing = EffectTiming.EnterTrigger,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Search, Args = new Array<string> { "类别:任务", "手牌", "展示" } },
                },
                CardText = "进场触发：从你的牌库中寻找一张任务牌，展示该牌后置于你的手中，然后洗牌。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ058_2_WinAreaCanMoveCoreInsteadOfDeckBottom",
                Timing = EffectTiming.OnAreaWon,
                Condition = new EffectCondition { Predicate = "WinnerIsSelf&OwnCoreIsInTriggerArea" },
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Move, Args = new Array<string> { "本方核心角色", "选择相邻地区" },
                        RequirePredicate = "OwnCoreIsInTriggerArea" },
                },
                CardText = "触发：当你赢得一个地区时，你可以将位于该地区的本方核心角色移动至相邻地区，而非置于牌库底。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ058_3_OwnCoreGainsBlackEyeBlackBladeAndManeuver",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                IsAura = true,
                AuraTargetsOwnCore = true,
                AuraRelation = "本方",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new() { Kind = "Icon", Value = "黑眼", Amount = 1 },
                    new() { Kind = "Icon", Value = "黑刀", Amount = 1 },
                    new() { Kind = "Keyword", Value = "机动", Amount = 1 },
                },
                CardText = "持续：本方核心角色获得［黑眼］［黑刀］和机动。",
            });
        });
    }
}
