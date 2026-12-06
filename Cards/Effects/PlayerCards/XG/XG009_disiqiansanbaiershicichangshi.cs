using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG009_disiqiansanbaiershicichangshi_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG009_disiqiansanbaiershicichangshi", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG009_1_SearchCosineAfterDuel",
                Timing = EffectTiming.OnSecretDuelEnded,
                CardText = "隐秘：在本次隐秘对抗后，自你的牌库中寻找一张名为余弦切的牌，将你的牌库洗牌，然后将其展示并将其置于你的牌库顶。",
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Search,
                        Args = new Array<string> { "名称:余弦切", "牌库顶", "展示" } },
                },
            });
            var target = new TargetSpec
            {
                Kind = TargetKind.Character, NeedsSelection = true, Filter = "子类别:法师", StructuredFilter = true,
                SpecAlt = new TargetSpec
                {
                    Kind = TargetKind.Character, NeedsSelection = true, Filter = "!子类别:人类", StructuredFilter = true,
                },
            };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG009_2_DestroyMageOrNonhuman",
                Timing = EffectTiming.OnSorceryCast, PlayTiming = PlayTiming.Response,
                CardText = "快速行动：消灭目标法师或非人类角色。",
                Target = target,
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Destroy } },
            });
        }
    }
}
