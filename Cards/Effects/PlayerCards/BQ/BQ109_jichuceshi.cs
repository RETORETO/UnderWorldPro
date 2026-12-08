using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ109_jichuceshi_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ109_jichuceshi", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ109_1_CoreCommandModes",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,
                Duration = "直到回合结束",
                Target = new TargetSpec { NeedsSelection = false },
                Modes = new Array<EffectMode>
                {
                    new()
                    {
                        Label = "重置本方核心并移动到目标地区",
                        CardText = "重置本方核心角色，将其移动到目标地区。",
                        Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
                        Actions = new Array<EffectAction>
                        {
                            new() { Verb = ActionVerb.Untap, Args = new Array<string> { "本方核心角色" } },
                            new() { Verb = ActionVerb.Move, Args = new Array<string> { "本方核心角色" } },
                        },
                    },
                    new()
                    {
                        Label = "本方核心本回合+1防御，抓一张牌",
                        CardText = "本方核心角色获得+1防御力直到回合结束，抓一张牌。",
                        Target = new TargetSpec { NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            new() { Verb = ActionVerb.Gain, Args = new Array<string> { "防御", "1", "本方核心角色" } },
                            new() { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                        },
                    },
                    new()
                    {
                        Label = "在目标任务地区上放置本方势力标志",
                        CardText = "在目标任务地区上放置一个本方势力标志。",
                        Target = new TargetSpec
                        {
                            Kind = TargetKind.Area, NeedsSelection = true,
                            Restrictions = new Array<TargetRestriction> { TargetRestriction.TaskArea },
                        },
                        Actions = new Array<EffectAction>
                        {
                            new() { Verb = ActionVerb.PlaceToken, Args = new Array<string> { "势力标志", "1", "", "目标地区" } },
                        },
                    },
                },
            });
        });
    }
}
