using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ009_jingshenmaodian_Effects
    {
        public const string Name = "精神锚点";

        public static void Register() => CardEffectFactory.Register("BQ009_jingshenmaodian", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ009_1_NoResolutionEffect",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { NeedsSelection = false },
                CardText = "结算此牌没有效果。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ009_3_WhenSealedOnOwnCouncil",
                Timing = EffectTiming.OnSealed,
                Scope = ZoneScope.SealedZone,
                SealedOnFriendlyCouncil = true,
                Forced = false,
                Target = new TargetSpec { NeedsSelection = false },
                Modes = new Array<EffectMode>
                {
                    new()
                    {
                        Label = "遏制1",
                        Target = new TargetSpec { NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            new() { Verb = ActionVerb.Curb, Args = new Array<string> { "1" } },
                        },
                    },
                    new()
                    {
                        Label = "预测1",
                        Target = new TargetSpec { NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            new() { Verb = ActionVerb.Predict, Args = new Array<string> { "1" } },
                        },
                    },
                },
                CardText = "触发：当精神锚点被封印在本方秘社上时，你可以遏制1或预测1。",
            });
        });
    }
}
