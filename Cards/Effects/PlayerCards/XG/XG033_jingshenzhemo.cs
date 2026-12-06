using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG033_jingshenzhemo_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG033_jingshenzhemo", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG033_1_TraumaDuelAndDestroy", Timing = EffectTiming.OnSorceryCast, PlayTiming = PlayTiming.MainPhase,
                CardText = "行动：目标敌方玩家选择一个其所操控的角色，该角色受到1点创伤伤害。进行一次隐秘对抗。然后若你的隐秘等级高于敌方玩家，消灭所有其上有创伤标志的角色。",
                Target = new TargetSpec { Kind = TargetKind.Player, NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Enemy } },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.DealDamage, Args = new Array<string> { "1", "创伤", "目标玩家自选其角色" } },
                    new EffectAction { Verb = ActionVerb.SecretDuel },
                    new EffectAction { Verb = ActionVerb.DestroyAll, ThenDependent = true,
                        RequirePredicate = "隐秘等级高于对手", Args = new Array<string> { "角色", "任意", "有创伤标志" } },
                },
            });
        }
    }
}
