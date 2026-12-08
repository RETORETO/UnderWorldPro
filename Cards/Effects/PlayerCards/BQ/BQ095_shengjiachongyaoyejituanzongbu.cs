using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ095_shengjiachongyaoyejituanzongbu_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ095_shengjiachongyaoyejituanzongbu", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly) };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ095_2_OpenHeadquarters",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AttachTarget,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new() { Verb = ActionVerb.OpenGraveyardHeadquarters } },
                CardText = "进场触发：为本方秘社创建一个名为集团总部的区域。将本方墓地中的所有牌置于集团总部区。本局游戏中，你所拥有的卡牌上注明本方墓地的，改为集团总部区，将被置入本方墓地的牌，改为置入集团总部区。",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ095_3_PrepareDrawThenDiscard",
                Timing = EffectTiming.OnTurnStarted,
                Scope = ZoneScope.AttachTarget,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Draw, Args = new Array<string> { "2" } },
                    new()
                    {
                        Verb = ActionVerb.Discard,
                        Args = new Array<string> { "1", "自己", "自选" },
                        ThenDependent = true,
                    },
                },
                CardText = "准备步骤触发：抓两张牌，然后弃一张牌。",
            });
        }
    }
}
