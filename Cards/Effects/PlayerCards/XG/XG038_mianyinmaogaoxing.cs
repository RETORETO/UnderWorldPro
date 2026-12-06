using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG038_mianyinmaogaoxing_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG038_mianyinmaogaoxing", Build);

        private static void Build(PlayerCardData data)
        {
            var withdraw = KeywordEffects.Withdraw();
            withdraw.EffectId = "XG038_2_Withdraw";
            withdraw.PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.CouncilMark, Param = CouncilMarks.Secret, Amount = 1 };
            data.EffectDataList.Add(withdraw);
            var noEquipment = KeywordEffects.CannotBeAttached();
            noEquipment.EffectId = "XG038_3_NoEquipment";
            data.EffectDataList.Add(noEquipment);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG038_4_EnterDuel", Timing = EffectTiming.EnterTrigger,
                CardText = "进场触发：进行一次隐秘对抗。然后若你的隐秘等级高于敌方玩家，抓一张牌。",
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.SecretDuel },
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" },
                        ThenDependent = true, RequirePredicate = "隐秘等级高于对手" },
                },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG038_5_SorceryTargetProtection", Timing = EffectTiming.Static, Scope = ZoneScope.AreaZone,
                CardText = "持续：不能被事务牌指定为目标。",
                BlocksSorceryTarget = true,
            });
        }
    }
}
