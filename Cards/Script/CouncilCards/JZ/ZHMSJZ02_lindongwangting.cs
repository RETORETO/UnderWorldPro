using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Script.CouncilCards.JZ
{
    [GlobalClass]
    public partial class ZHMSJZ02_lindongwangting : CouncilCardData
    {
        public ZHMSJZ02_lindongwangting()
        {
            StaticEffectList.Add(new EffectData
            {
                EffectId = "ZHMSJZ02_1_SacrificeAndRevert",
                CardText = "准备步骤强制触发：每位玩家牺牲一个角色，然后若场上没有角色，转变。",
                Timing = EffectTiming.OnTurnStarted, Scope = ZoneScope.CouncilZone, Forced = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.SacrificeChoice, Args = new Array<string> { "角色", "每位玩家" } },
                    new EffectAction { Verb = ActionVerb.TransformCard, RequirePredicate = "场上无正面角色" },
                },
            });
        }
    }
}
