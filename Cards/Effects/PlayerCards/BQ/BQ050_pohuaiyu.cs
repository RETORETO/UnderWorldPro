using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ050_pohuaiyu_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ050_pohuaiyu", card =>
        {
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ050_2_NonAssetWhenExposed";
            nonAsset.CardText = "【暴露】非资产";
            nonAsset.PrereqSpec = new ContinuousPrereqSpec
            {
                Kind = PrereqKind.CouncilMark, Param = CouncilMarks.Exposed, Amount = 1,
            };
            card.EffectDataList.Add(nonAsset);
            card.ExtraCost = new ExtraCostSpec
            {
                Kind = ExtraCostKind.ConditionalDiscount,
                ConditionKind = ExtraCostDiscountCondition.ControlsOwnCore,
                DiscountAmount = 3,
            };
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ050_4_DamageCharacterAndDestroyEnemyCouncilAttachment",
                Timing = EffectTiming.OnSorceryCast,
                ModePickMinimum = 1,
                ModePickCount = 2,
                CardText = "行动：选择一项或多项。对目标角色造成1点伤害。消灭结附于敌方秘社的目标附属。",
                Modes = new Array<EffectMode>
                {
                    Mode("BQ050_MODE1_DamageCharacter", "对目标角色造成1点伤害",
                        new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true },
                        new EffectAction { Verb = ActionVerb.DealDamage, Args = new Array<string> { "1" }, TargetSlot = 1 }),
                    Mode("BQ050_MODE2_DestroyEnemyCouncilAttachment", "消灭结附于敌方秘社的目标附属",
                        new TargetSpec
                        {
                            Kind = TargetKind.Attachment,
                            NeedsSelection = true,
                            Restrictions = new Array<TargetRestriction> { TargetRestriction.HostIsEnemyCouncil },
                        },
                        new EffectAction { Verb = ActionVerb.Destroy, TargetSlot = 1 }),
                },
            });
        });

        private static EffectMode Mode(string id, string label, TargetSpec spec, EffectAction action)
            => new()
            {
                Label = label,
                Target = spec,
                Effect = new EffectData
                {
                    EffectId = id,
                    Timing = EffectTiming.OnSorceryCast,
                    SequentialSlots = true,
                    MinChosenSlots = 1,
                    TargetSlots = new Array<TargetSlot> { new() { Label = label, Spec = spec } },
                    Actions = new Array<EffectAction> { action },
                },
            };
    }
}
