using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH058_huangjiaojiayouzhan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH058_huangjiaojiayouzhan", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH058_2_EnterMoveFriendlyCovert",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AreaZone,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Covert,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
                Actions = new Array<EffectAction>
                {
                    new()
                    {
                        Verb = ActionVerb.Move,
                        Args = new Array<string> { "目标", "发动时地区" },
                        RequireSourceVersionUnchanged = true,
                    },
                },
                CardText = "进场触发：你可以将目标本方暗藏者移动至本地区。",
            });
        }
    }
}
