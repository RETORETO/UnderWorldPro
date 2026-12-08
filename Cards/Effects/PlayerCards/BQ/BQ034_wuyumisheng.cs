using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ034_wuyumisheng_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ034_wuyumisheng", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ034_2_ShownInSecretDuelDrinksWithTarget",
                Timing = EffectTiming.OnSecretDuelEnded,
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly, TargetRestriction.CurrentSubCategory },
                    Param = "吸血鬼",
                },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.DrinkBlood, Args = new Array<string> { "1", "目标" } },
                },
                CardText = "在本次隐秘对抗后，目标本方吸血鬼饮血1。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ034_3_EnterDrinkBlood",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.DrinkBlood, Args = new Array<string> { "1", "自身" } },
                },
                CardText = "进场触发：饮血1。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ034_4_SacrificeAttachmentToTerminateTargetingCard",
                Timing = EffectTiming.OnBecomeTarget,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                EventRequiresCardPlay = true,
                EventCardRelation = "敌方",
                EventSubjectRequiresFaceUpCharacter = true,
                EventSubjectRelation = "本方",
                EventSubjectFilter = "子类别:吸血鬼",
                TargetIsEventCard = true,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.SacrificeTargetHostAttachmentToTerminate },
                },
                CardText = "当一个本方吸血鬼角色成为敌方卡牌的目标时，你可以牺牲一个结附于其上的本方附属，然后终止该卡牌。",
            });
        });
    }
}
