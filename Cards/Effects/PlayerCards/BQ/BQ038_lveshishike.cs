using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ038_lveshishike_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ038_lveshishike", card =>
        {
            card.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly) };
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ038_2_DrinkOnEachFriendlyStrike",
                Timing = EffectTiming.OnStrikeStacked,
                Scope = ZoneScope.AttachTarget,
                Forced = false,
                EventCardRelation = "本方",
                EventCardRequiresFieldCharacter = true,
                TargetIsEventCard = true,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.DrinkBlood, Args = new Array<string> { "1", "目标" } },
                },
                CardText = "每当一个本方角色袭击时，你可以令其饮血1。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ038_3_DuelBonusPerFriendlyCharacterWithGear",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                ContinuousEffect = "隐秘对抗展示加成",
                SecretDuelShownBonusExpr = "计数:本方附属角色:子类别:装备,武器,状态",
                CardText = "在进行隐秘对抗时，你所展示的牌获得+X，X等于结附有装备、武器或状态附属牌的本方角色数量。",
            });
        });
    }
}
