using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ049_tunshimanyan_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ049_tunshimanyan", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ049_1_CoreCommandModes",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,
                Duration = "直到回合结束",
                Target = new TargetSpec { NeedsSelection = false },
                Modes = new Array<EffectMode>
                {
                    new()
                    {
                        Label = "牺牲一个角色并获得4名誉点",
                        CardText = "牺牲一个角色，你获得4【名誉点】。",
                        Target = new TargetSpec { NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            new() { Verb = ActionVerb.SacrificeChoice, Args = new Array<string> { "角色", "自己", "任意" } },
                            new() { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "名誉点", "4", "己方秘社" } },
                        },
                    },
                    new()
                    {
                        Label = "令本方核心和触手获得机动并获得1名誉点",
                        CardText = "本方核心角色和触手角色获得机动直到回合结束。你获得1【名誉点】。",
                        Target = new TargetSpec { NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            new() { Verb = ActionVerb.Gain, Args = new Array<string> { "机动", "1", "本方核心角色与触手角色" } },
                            new() { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "名誉点", "1", "己方秘社" } },
                        },
                    },
                    new()
                    {
                        Label = "在目标地区生成触手，并在本方任务地区放置势力标志",
                        CardText = "在目标地区生成一个触手指示物角色。若该地区是本方任务地区，在该地区上放置一个本方势力标志。",
                        Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
                        Actions = new Array<EffectAction>
                        {
                            new() { Verb = ActionVerb.GenerateToken, Args = new Array<string> { "TK010_chushou", "1", "目标地区" } },
                            new() { Verb = ActionVerb.PlaceToken, Args = new Array<string> { "势力标志", "1", "", "目标地区" },
                                RequirePredicate = "TargetAreaIsFriendlyTask" },
                        },
                    },
                },
            });
        });
    }
}
