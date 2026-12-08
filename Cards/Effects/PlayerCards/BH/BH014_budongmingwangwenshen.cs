using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH014_budongmingwangwenshen_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH014_budongmingwangwenshen", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character, TargetRestriction.Friendly),
            };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH014_2_HostPowerDefenseRenownHunter",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                GrantToHost = true,
                ContinuousGrants = new Array<EffectGrant>
                {
                    new() { Kind = "Icon", Value = "黑星", Amount = 1 },
                    new() { Kind = "Attribute", Value = "势力", Amount = 1 },
                    new() { Kind = "Attribute", Value = "防御", Amount = 1 },
                    new() { Kind = "Keyword", Value = "威名", Amount = 1 },
                    new() { Kind = "SubCategory", Value = "猎手", Amount = 1 },
                },
                CardText = "持续：受此结附的角色获得［黑星］和+1防御力，并获得威名，且额外具有猎手类别。",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH014_2_HostFirstPlayerBarrier",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                GrantToHost = true,
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.FirstPlayerMark },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new() { Kind = "Keyword", Value = "屏障", Amount = 1 },
                },
                CardText = "持续：若你具有先手标志，受此结附的角色获得屏障。",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH014_3_FriendlyDestructionProtectionSnapshot",
                Timing = EffectTiming.AttachmentActivated,
                Scope = ZoneScope.AttachTarget,
                ActivateWindow = "快速",
                ActivateCondition = "横置本角色",
                Cost = 1,
                SacrificeCost = new SacrificeCostSpec { SubCategories = new Array<string> { "猎手" } },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.PreventDestructionUntilTurnEnd, Args = new Array<string> { "本方所有角色" } },
                },
                CardText = "快速行动1，横置，牺牲一个猎手角色：本回合中，所有本方角色不能被消灭。",
            });
        }
    }
}
