using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG008_shayijinran_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG008_shayijinran", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG008_1_BattleAtTargetArea", Timing = EffectTiming.OnSorceryCast,
                CardText = "行动：选择目标地区，在该地区进行一次战斗对抗。若本方秘社上没有【暴露】，参与此次战斗对抗的目标本方角色获得［黑刀］直到回合结束。",
                SequentialSlots = true,
                TargetSlots = new Array<TargetSlot>
                {
                    new TargetSlot
                    {
                        Label = "战斗地区", Optional = false,
                        Spec = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
                    },
                    new TargetSlot
                    {
                        Label = "本地区本方角色", SameAsChosenArea = true,
                        Spec = new TargetSpec
                        {
                            Kind = TargetKind.Character, NeedsSelection = true,
                            Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                        },
                    },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Strength, TargetSlot = 2,
                        Args = new Array<string> { "目标地区", "黑刀", CouncilMarks.Exposed },
                    },
                },
                Duration = "直到回合结束",
            });
        }
    }
}
