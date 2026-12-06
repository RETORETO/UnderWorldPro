using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG022_matutapadukeni_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG022_matutapadukeni", Build);

        private static void Build(PlayerCardData data)
        {
            var slow = KeywordEffects.Slow();
            slow.EffectId = "XG022_1_Slow";
            data.EffectDataList.Add(slow);
            var renown = KeywordEffects.RenownKeyword();
            renown.EffectId = "XG022_2_Renown";
            data.EffectDataList.Add(renown);
            var renownTrigger = KeywordEffects.Renown();
            renownTrigger.EffectId = "XG022_2_RenownTrigger";
            data.EffectDataList.Add(renownTrigger);
            var famous = KeywordEffects.Famous();
            famous.EffectId = "XG022_3_Famous";
            famous.PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.CouncilMark, Param = CouncilMarks.Secret, Amount = 1 };
            data.EffectDataList.Add(famous);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG022_4_LoseSlow", Timing = EffectTiming.Continuous, Scope = ZoneScope.AreaZone,
                DeniedKeyword = "迟缓", KeywordDenialScope = "自身",
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.CouncilMark, Param = CouncilMarks.Secret, Amount = 1 },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG022_5_TapFindShield", Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速", ActivateCondition = "横置本角色",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                CardText = "快速行动，横置：自你的牌库中寻找一张名为光能盾的牌，展示后置于你的手中，然后洗牌。",
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Search, Args = new Array<string> { "名称:光能盾", "手牌", "展示" } },
                },
            });
        }
    }
}
