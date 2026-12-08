using Godot.Collections;
using Script.Data.Effects;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ063_shenhuaweiyan_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ063_shenhuaweiyan", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ063_2_CoreCommandModes",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                Target = new TargetSpec { NeedsSelection = false },
                Modes = new Array<EffectMode>
                {
                    new()
                    {
                        Label = "将本方核心或触手所在地区的角色翻面",
                        CardText = "将所有本方核心角色和触手角色所在地区的角色翻面为暗藏者。遏制1。",
                        Target = new TargetSpec { NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            new() { Verb = ActionVerb.AffectCoreAndTentacleAreas, Args = new Array<string> { "潜伏" } },
                            new() { Verb = ActionVerb.Curb, Args = new Array<string> { "1" } },
                        },
                    },
                    new()
                    {
                        Label = "将本方核心或触手所在地区的暗藏者移回手牌",
                        CardText = "将所有本方核心角色和触手角色所在地区的暗藏者移回其拥有者手上。遏制1。",
                        Target = new TargetSpec { NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            new() { Verb = ActionVerb.AffectCoreAndTentacleAreas, Args = new Array<string> { "回手" } },
                            new() { Verb = ActionVerb.Curb, Args = new Array<string> { "1" } },
                        },
                    },
                    new()
                    {
                        Label = "发动两次【核心】能力",
                        CardText = "发动两次【核心】能力。遏制1。",
                        Target = new TargetSpec { NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            // Q04：两次均用入栈时记录的能力，第一次未能发动也继续第二次。
                            new() { Verb = ActionVerb.InvokeCoreAbility, Args = new Array<string> { "入栈快照" } },
                            new() { Verb = ActionVerb.InvokeCoreAbility, Args = new Array<string> { "入栈快照" } },
                            new() { Verb = ActionVerb.Curb, Args = new Array<string> { "1" } },
                        },
                    },
                },
            });
        });
    }
}
