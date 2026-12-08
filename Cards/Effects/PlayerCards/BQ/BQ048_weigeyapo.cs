using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ048_weigeyapo_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ048_weigeyapo", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ048_1_CoreCommandModes",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,
                Target = new TargetSpec { NeedsSelection = false },
                Modes = new Array<EffectMode>
                {
                    new()
                    {
                        Label = "重置本方核心角色并放置黑刀标志",
                        CardText = "重置本方核心角色，并在其上放置一个［黑刀］能力图标标志。",
                        Target = new TargetSpec { NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            new() { Verb = ActionVerb.Untap, Args = new Array<string> { "本方核心角色" } },
                            new() { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "黑刀", "1", "本方核心角色" } },
                        },
                    },
                    new()
                    {
                        Label = "对核心角色或触手所在地区的目标角色造成1点伤害",
                        CardText = "对本方核心角色或触手角色所在地区的目标角色造成1点伤害。",
                        Target = new TargetSpec
                        {
                            Kind = TargetKind.Character,
                            NeedsSelection = true,
                            AllAreas = true,
                            Restrictions = new Array<TargetRestriction> { TargetRestriction.InFriendlyCoreOrTentacleArea },
                        },
                        Actions = new Array<EffectAction> { new() { Verb = ActionVerb.DealDamage, Args = new Array<string> { "1" } } },
                    },
                    new()
                    {
                        Label = "发动一次【核心】能力",
                        CardText = "发动一次【核心】能力。",
                        Target = new TargetSpec { NeedsSelection = false },
                        Actions = new Array<EffectAction> { new() { Verb = ActionVerb.InvokeCoreAbility } },
                    },
                },
            });
        });
    }
}
