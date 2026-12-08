using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ045_zhuizongzhehekate_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ045_zhuizongzhehekate", card =>
        {
            var shield = KeywordEffects.Shield(1);
            shield.EffectId = "BQ045_1_SecretShield";
            shield.Condition = new EffectCondition { Predicate = "CouncilMarkAtLeast", Param = "隐秘,1" };
            shield.CardText = "【隐秘】护盾1";
            card.EffectDataList.Add(shield);

            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ045_2_TapTentacleDestroyLockedAndRenown",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "行动",
                Cost = 2,
                CardCost = new CardCostSpec
                {
                    FromZone = "场上争夺区",
                    Filter = "类别:角色;名称:触手",
                    UntappedOnly = true,
                    CostAction = new EffectAction { Verb = ActionVerb.Tap, Args = new Array<string> { "目标" } },
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character, IncludeCovert = true, AllAreas = true, CanTargetSelf = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.HasCounter }, Param = "锁定标志",
                },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Destroy },
                    new() { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "名誉点", "1", "己方秘社" } },
                },
                CardText = "行动，2，横置一个本方触手角色：消灭其上有锁定标志的角色或暗藏者，你获得1【名誉点】。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ045_3_CoreLockAndCurb",
                Timing = EffectTiming.CoreAbility,
                Target = new TargetSpec { Kind = TargetKind.Character, IncludeCovert = true, AllAreas = true, CanTargetSelf = true },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "锁定标志", "1", "上一条动作卡" }, ThenDependent = true },
                    new() { Verb = ActionVerb.Curb, Args = new Array<string> { "1" } },
                },
                CardText = "【核心】在目标角色或暗藏者上放置一个锁定标志。遏制1。",
            });
        });
    }
}
