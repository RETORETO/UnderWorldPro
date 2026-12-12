using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    public static class JZ027_hadashaaifuluode_Effects
    {
        public static void Register() => CardEffectFactory.Register("JZ027_hadashaaifuluode", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ027_1_ControlHumanUntilLeave",
                CardText = "现身触发：你获得本地区的目标人类角色的操控权，该角色额外获得奴仆类别。该能力持续到哈达莎·爱弗罗德离场为止。",
                Timing = EffectTiming.UncoverTrigger, Scope = ZoneScope.AreaZone,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character, CanTargetSelf = true, Param = "人类",
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.LocalZone, TargetRestriction.CurrentSubCategory },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.GainControl, RequireSourceVersionUnchanged = true,
                        Args = new Array<string> { "目标", "直到来源离场", "", "奴仆", "目标翻面结束" } },
                },
            });
        }
    }
}
