using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG003_aliadeniedemozhou_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG003_aliadeniedemozhou", Build);

        private static void Build(PlayerCardData data)
        {
            var keyword = KeywordEffects.NonAsset();
            keyword.EffectId = "XG003_1_NonAsset";
            keyword.CardText = "非资产";
            data.EffectDataList.Add(keyword);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG003_2_PreventTermination",
                Timing = EffectTiming.Static,
                PreventStackTermination = true,
                CardText = "阿里阿德涅的魔咒不能被终止。",
            });

            TargetSpec WithDomain(TargetKind kind) => new TargetSpec
            {
                Kind = kind,
                NeedsSelection = true,
                Restrictions = new Array<TargetRestriction> { TargetRestriction.HasMagicDomainIcon },
            };
            var target = WithDomain(TargetKind.Character);
            target.KindAlt = TargetKind.Attachment;
            target.SpecAlt = WithDomain(TargetKind.Asset);
            target.StructuredFilter = true;
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character, TargetRestriction.HasMagicDomainIcon),
                TargetRule.Make(TargetKind.Attachment, TargetRestriction.HasMagicDomainIcon),
                TargetRule.Make(TargetKind.Asset, TargetRestriction.HasMagicDomainIcon),
            };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG003_3_BottomDeck",
                Timing = EffectTiming.OnSorceryCast,
                CardText = "行动：将目标具有魔法领域图标的角色、附属或资产置于其拥有者的牌库底。",
                Target = target,
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "目标", "牌库底", "正面", "拥有者" } },
                },
            });
        }
    }
}
