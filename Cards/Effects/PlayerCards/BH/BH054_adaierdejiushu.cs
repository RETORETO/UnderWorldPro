using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH054_adaierdejiushu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH054_adaierdejiushu", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character, TargetRestriction.Friendly),
            };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH054_2_FlickerWhenEnemyTargetsHost",
                Timing = EffectTiming.OnBecomeTarget,
                Scope = ZoneScope.AttachTarget,
                Forced = true,
                EventCardIsAttachHost = true,
                EventSubjectFilter = "类别:角色",
                TargetIsEventCard = true,
                Condition = new EffectCondition { Predicate = "TriggerByEnemy" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Flicker, RequireSourceVersionUnchanged = true },
                },
                CardText = "强制触发：当受此结附的角色成为敌方卡牌或能力的目标时，令其闪烁。",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH054_3_QuickHandFlickerWithSecret",
                Timing = EffectTiming.AttachmentActivated,
                Scope = ZoneScope.HandZone,
                ActivateWindow = "快速",
                ActivateCondition = "弃置本卡",
                Cost = 2,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    StructuredFilter = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
                Actions = new Array<EffectAction>
                {
                    new()
                    {
                        Verb = ActionVerb.Flicker,
                        RequirePredicate = "CouncilMarkAtLeast",
                        RequireParam = CouncilMarks.Secret + ",1",
                    },
                },
                CardText = "快速手牌行动2，从你手中弃掉阿黛尔的救赎：若本方秘社上有【隐秘】，令目标本方角色闪烁。",
            });
        }
    }
}
