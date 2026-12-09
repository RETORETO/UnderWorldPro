using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ056_bianyijingtan_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ056_bianyijingtan", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ056_1_WhiteEyeWithLocalLockedEnemy",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.LocalEnemyHasMarker, Param = "锁定标志" },
                ContinuousGrants = new Array<EffectGrant> { new() { Kind = "Icon", Value = "白眼", Amount = 1 } },
                CardText = "持续：若本地区有具有锁定标志的敌方角色或暗藏者，便衣警探获得［白眼］。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ056_2_FriendlyCoreEnterLockAndCurb",
                Timing = EffectTiming.EnterTriggerOther,
                Scope = ZoneScope.AreaZone,
                EventCardMustBeOwnCore = true,
                EventCardRequiresFieldCharacter = true,
                EventCardRelation = "本方",
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    IncludeCovert = true,
                    AllAreas = true,
                    CanTargetSelf = true,
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "锁定标志", "1", "目标" } },
                    new() { Verb = ActionVerb.Curb, Args = new Array<string> { "1" }, ThenDependent = true },
                },
                CardText = "触发：当本方核心角色进场时，在目标角色或暗藏者上放置一个锁定标志，然后遏制1。",
            });
        });
    }
}
