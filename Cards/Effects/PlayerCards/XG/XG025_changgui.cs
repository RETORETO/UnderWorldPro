using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG025_changgui_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG025_changgui", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG025_1_Spirit", Timing = EffectTiming.Continuous, Scope = ZoneScope.AreaZone,
                CardText = "灵体",
                ContinuousGrants = new Array<EffectGrant> { new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 } },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG025_2_MoveAdjacentEnemy", Timing = EffectTiming.CharacterActivated, Scope = ZoneScope.AreaOrSealedOnCharacter,
                CardText = "行动1：将相邻地区的目标敌方角色移动到本地区。该能力每回合只能发动一次。若伥鬼被封印在角色上，该能力也可发动。",
                ActivateWindow = "行动", Cost = 1, MaxUsesPerTurn = 1,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character, NeedsSelection = true, AdjacentToSourceArea = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Enemy },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Move, Args = new Array<string> { "目标", "发动时地区" } },
                },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG025_3_DeathSealSelf", Timing = EffectTiming.OnCardDied, Scope = ZoneScope.AreaZone,
                CardText = "死亡触发：若本方秘社上有【隐秘】，从墓地将伥鬼封印在目标角色上。",
                EventCardMustBeSelf = true,
                Condition = new EffectCondition { Predicate = "CouncilMarkAtLeast", Param = "隐秘,1", PredicateAtTriggerOnly = true },
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true, CanTargetSelf = true },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Seal, Args = new Array<string> { "死亡角色", "目标" } },
                },
            });
        }
    }
}
