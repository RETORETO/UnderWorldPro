using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ060_liebian_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ060_liebian", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ060_2_CoreCommandModes",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,
                Target = new TargetSpec { NeedsSelection = false },
                Modes = new Array<EffectMode>
                {
                    new()
                    {
                        Label = "在本方核心角色上放置护盾标志",
                        CardText = "在本方核心角色上放置一个护盾标志。",
                        Target = new TargetSpec { NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            new() { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { GameMarkers.Shield, "1", "本方核心角色" } },
                        },
                    },
                    new()
                    {
                        Label = "进行一次隐秘对抗",
                        CardText = "进行一次隐秘对抗。",
                        Target = new TargetSpec { NeedsSelection = false },
                        Actions = new Array<EffectAction> { new() { Verb = ActionVerb.SecretDuel } },
                    },
                    new()
                    {
                        Label = "在目标地区生成触手",
                        CardText = "在目标地区生成一个触手指示物角色。",
                        Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
                        Actions = new Array<EffectAction>
                        {
                            new() { Verb = ActionVerb.GenerateToken, Args = new Array<string> { "TK010_chushou", "1", "目标地区" } },
                        },
                    },
                },
            });
        });
    }
}
