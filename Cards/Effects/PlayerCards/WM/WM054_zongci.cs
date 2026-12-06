using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    public static class WM054_zongci_Effects
    {
        public static void Register() => CardEffectFactory.Register("WM054_zongci", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM054_2_ProtectHandFromEnemyDiscard",
                CardText = "持续：敌方卡牌或能力不能使你从手上弃牌。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.BlockEnemyEffectDiscard },
                },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM054_3_GraveCharacterToBottom",
                CardText = "行动1，横置：将任一玩家墓地中的目标角色置于其拥有者的牌库底。",
                Timing = EffectTiming.AttachmentActivated,
                Scope = ZoneScope.AttachTarget,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 1,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Graveyard,
                    NeedsSelection = true,
                    Filter = "类别:角色",
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "目标", "牌库底", "正面", "拥有者" },
                    },
                },
            });
        }
    }
}
