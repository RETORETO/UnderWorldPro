using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ065_jihuaxiugesi_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ065_jihuaxiugesi", card =>
        {
            card.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly) };
            card.SecretPlan = true;
            card.SecretPlanNeedsCovertMark = true;
            card.CanAdvance = true;
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ065_4_AdvanceToPrintedCoreCostAndPlaceWithOptionalShield",
                Timing = EffectTiming.OnMarkerPlaced,
                Scope = ZoneScope.AttachTarget,
                Forced = true,
                RequiredPlacedMarkerNames = GameMarkers.Advance,
                RequiredPlacedMarkerThresholdExpr = "本方核心角色:印刷费用:修格斯",
                EventCardMustBeSelf = true,
                RevealSecretPlanOnTrigger = true,
                RequireSourceVersionUnchanged = true,
                NeedsAreaTarget = true,
                Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true, AllAreas = true },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Sacrifice },
                    new() { Verb = ActionVerb.MoveCoreFromCoreArea,
                        Args = new Array<string> { "目标地区", "修格斯" }, ThenDependent = true },
                    new() { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { GameMarkers.Shield, "1", "上一条动作卡" },
                        RequirePredicate = "OwnCoreIsInPlay", Optional = true, ThenDependent = true },
                },
                CardText = "强制触发：达成推进X时，牺牲计划：修格斯，将你的副名称为修格斯的核心角色从本方核心区放置进场并置于目标地区，你可以在该角色上额外放置一个护盾标志。X等于该角色牌的印刷费用。",
            });
        });
    }
}
