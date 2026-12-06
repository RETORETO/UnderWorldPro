using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG026_kanchangdashou_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG026_kanchangdashou", Build);

        private static void Build(PlayerCardData data)
        {
            var guard = KeywordEffects.Guard(1);
            guard.EffectId = "XG026_1_Guard";
            guard.PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.CouncilMark, Param = CouncilMarks.Secret, Amount = 1 };
            data.EffectDataList.Add(guard);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG026_2_WhiteStar", Timing = EffectTiming.Continuous, Scope = ZoneScope.AreaZone,
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.AreaMarkOwner, Param = "自己", Amount = 1 },
                ContinuousGrants = new Array<EffectGrant> { new EffectGrant { Kind = "Icon", Value = "白星", Amount = 1 } },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG026_3_SacrificeForBarrier", Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速", ActivateCondition = "牺牲本角色", Cost = 1, Duration = "回合结束",
                CardText = "快速行动1，牺牲看场打手，目标本方附属获得屏障直到回合结束。",
                Target = new TargetSpec { Kind = TargetKind.Attachment, NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly } },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "屏障", "1", "目标" } },
                },
            });
        }
    }
}
