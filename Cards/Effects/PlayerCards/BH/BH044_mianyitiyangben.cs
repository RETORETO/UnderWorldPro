using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH044_mianyitiyangben_Effects
    {
        public static void Register() => CardEffectFactory.Register("BH044_mianyitiyangben", card =>
        {
            card.PlayableFromGraveyard = true;
            card.PlayFromGraveyardOnly = true;
            var industry = TargetRule.Make(TargetKind.Attachment, TargetRestriction.SubCardName, "圣甲虫产业");
            industry.Restrictions.Add(TargetRestriction.Friendly);
            card.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character, TargetRestriction.Friendly),
                industry,
            };
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BH044_2_HostCharacterDefenseAndDeathDomainProtection",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                GrantToHost = true,
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.HostKind, Param = "角色" },
                BlocksHostTargetingFromDomain = MagicDomain.Death,
                ContinuousGrants = new Array<EffectGrant> { new() { Kind = "Attribute", Value = "防御", Amount = 1 } },
                CardText = "持续：受此结附的角色获得+1防御力，且不能成为【死】卡牌或能力的目标。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BH044_3_HostAttachmentBlackEye",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                GrantToHost = true,
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.HostKind, Param = "附属" },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new() { Kind = "Icon", Value = "黑眼", Amount = 1 },
                    new() { Kind = "Attribute", Value = "调查", Amount = 1 },
                },
                CardText = "持续：受此结附的附属获得［黑眼］。",
            });
        });
    }
}
