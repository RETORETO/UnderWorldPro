using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ016_shoukunxianzi_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ016_shoukunxianzi", card =>
        {
            card.EffectDataList.Add(KeywordEffects.Public("BQ016_1a_Public"));
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ016_1b_CannotMove",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousEffect = "不能移动",
                StaticEffects = new Array<StaticEffect> { new() { Kind = StaticKind.CannotMoveWhileUnattached } },
                CardText = "不能移动",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ016_2_QuickSacrificeGrantBladeAndDeathDraw",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "快速",
                ActivateCondition = "牺牲本角色",
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new()
                    {
                        Verb = ActionVerb.GrantDeathTriggerUntilTurnEnd,
                        Args = new Array<string> { "子类别:仙灵,猎手", "黑刀" },
                        GrantedDeathTrigger = new EffectData
                        {
                            EffectId = "BQ016_GrantedDeathDraw",
                            CardText = "死亡触发：抓一张牌。",
                            Target = new TargetSpec { NeedsSelection = false },
                            Actions = new Array<EffectAction>
                            {
                                new() { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                            },
                        },
                    },
                },
                CardText = "快速行动，牺牲受困仙子：所有本方仙灵和猎手角色获得［黑刀］和“死亡触发：抓一张牌”直到回合结束。",
            });
        });
    }
}
