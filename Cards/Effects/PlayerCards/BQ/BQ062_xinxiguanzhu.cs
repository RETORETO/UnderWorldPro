using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ062_xinxiguanzhu_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ062_xinxiguanzhu", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ062_1_CoreCommandModes",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                Target = new TargetSpec { NeedsSelection = false },
                Modes = new Array<EffectMode>
                {
                    new()
                    {
                        Label = "为本方核心或触手放置黑眼，预测2",
                        CardText = "在本方核心角色或触手角色上放置一个［黑眼］能力图标标志。预测2。",
                        Target = new TargetSpec
                        {
                            Kind = TargetKind.Character, NeedsSelection = true,
                            Restrictions = new Array<TargetRestriction> { TargetRestriction.FriendlyCoreOrTentacle },
                        },
                        Actions = new Array<EffectAction>
                        {
                            new() { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "黑眼", "1", "目标" } },
                            new() { Verb = ActionVerb.Predict, Args = new Array<string> { "2" } },
                        },
                    },
                    new()
                    {
                        Label = "锁定目标角色或暗藏者，抓一张牌",
                        CardText = "在目标角色或暗藏者上放置一个锁定标志。抓一张牌。",
                        Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true, IncludeCovert = true },
                        Actions = new Array<EffectAction>
                        {
                            new() { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "锁定标志", "1", "目标" } },
                            new() { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                        },
                    },
                    new()
                    {
                        Label = "进行隐秘对抗，本方展示的命令牌+4",
                        CardText = "进行一次隐秘对抗，在本次隐秘对抗中你所展示的命令牌获得+4。",
                        Target = new TargetSpec { NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            new() { Verb = ActionVerb.SecretDuel, Args = new Array<string> { "加成|自己|子类别:命令|+4" } },
                        },
                    },
                },
            });
        });
    }
}
