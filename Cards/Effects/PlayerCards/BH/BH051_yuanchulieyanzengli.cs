using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH051_yuanchulieyanzengli_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH051_yuanchulieyanzengli", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character),
                TargetRule.Make(TargetKind.Attachment),
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH051_1_DuelSearchAndSeal",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    KindAlt = TargetKind.Attachment,
                    NeedsSelection = true,
                    StructuredFilter = true,
                    SpecAlt = new TargetSpec
                    {
                        Kind = TargetKind.Council,
                        NeedsSelection = true,
                        Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                    },
                },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.SecretDuel, Args = new Array<string> { "加成|自己|领域:星空|+3" } },
                    new() { Verb = ActionVerb.SearchDeckTopSealToTarget, Args = new Array<string> { "7", "1", "1" } },
                },
                CardText = "行动：进行一次隐秘对抗。本次隐秘对抗中你所展示的【星】牌获得+3。自你牌库顶的七张牌中寻找一张牌，将该牌封印在目标角色、附属或本方秘社上，将其余牌以随机顺序置于你的牌库底。若你赢得本次隐秘对抗，则改为寻找两张牌。",
            });
        }
    }
}
