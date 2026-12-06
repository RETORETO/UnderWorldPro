using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Script.CouncilCards.JZ
{
    [GlobalClass]
    public partial class MSJZ02_shengxiawangting : CouncilCardData
    {
        public MSJZ02_shengxiawangting()
        {
            var summon = new CouncilActivationOption { OptionName = "生成仙灵斗士" };
            summon.EffectDataList.Add(new EffectData
            {
                EffectId = "MSJZ02_1_SummonFairy",
                CardText = "行动3，横置：若你具有【先手标志】，则在目标地区上生成一个仙灵斗士角色指示物。",
                Timing = EffectTiming.CouncilActivated, ActivateWindow = "行动",
                ActivateCondition = "横置本角色", Cost = 3, NeedsAreaTarget = true,
                Target = null,
                Condition = new EffectCondition { Predicate = "具有先手标志" },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.GenerateToken,
                        Args = new Array<string> { "TK006_xianlingdoushi", "1", "目标地区" } },
                },
            });
            ActivationOptions.Add(summon);
            StaticEffectList.Add(new EffectData
            {
                EffectId = "MSJZ02_2_SummerToWinter",
                CardText = "强制触发：当你操控四个或更多仙灵角色时，转变。",
                Timing = EffectTiming.StateCondition, Scope = ZoneScope.CouncilZone, Forced = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Condition = new EffectCondition { Predicate = "AllySubCategoryCountAtLeast", Param = "仙灵,4" },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.TransformCard } },
            });
        }
    }
}
