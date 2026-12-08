using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH038_sangeyuanwang_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH038_sangeyuanwang", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH038_1_Famous",
                Timing = EffectTiming.Continuous,
                ContinuousGrants = new Array<EffectGrant>
                {
                    new() { Kind = "Keyword", Value = FamousKeywordRule.Keyword, Amount = 1 },
                },
                CardText = "传闻",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH038_2_ThreeCategoryReveals",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.RevealRepeatedCategoryToHandOrGrave, Args = new Array<string> { "3" } },
                },
                CardText = "行动：选择角色、附属或事务牌。展示你的牌库顶牌。若所展示的牌是你所选择的类别，将该牌置于你的手中，否则将该牌置于本方墓地。将该过程再重复两次。",
            });
        }
    }
}
