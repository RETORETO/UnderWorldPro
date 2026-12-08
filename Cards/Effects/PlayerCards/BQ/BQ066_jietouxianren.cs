using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ066_jietouxianren_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ066_jietouxianren", card =>
        {
            card.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly) };
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ066_2_SearchAndDeployTask",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AttachTarget,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Search, Args = new Array<string> { "类别:任务", "任务地区进场", "" } },
                },
                CardText = "进场触发：从你的牌库中寻找一张任务牌，将该牌放置进场，然后洗牌。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ066_3_CoreEntersTaskSacrificeAndPlacePower",
                Timing = EffectTiming.OnMoveOther,
                Scope = ZoneScope.AttachTarget,
                Forced = true,
                EventCardMustBeOwnCore = true,
                EventAreaMustBeTask = true,
                EventCardRequiresFieldCharacter = true,
                EventCardRelation = "本方",
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Sacrifice, Args = new Array<string> { "自身" } },
                    new() { Verb = ActionVerb.PlaceToken, Args = new Array<string> { "势力标志", "1", "", "目标地区" } },
                },
                CardText = "强制触发：当本方核心角色进入一个任务地区时，牺牲接头线人，在该地区上放置一个本方势力标志。",
            });
        });
    }
}
