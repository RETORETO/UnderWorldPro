using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ071_laomaidekaoguxuejia_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ071_laomaidekaoguxuejia", card =>
        {
            card.EffectDataList.Add(KeywordEffects.Public("BQ071_1_Public"));
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ071_2_SacrificeToReturnOneTargetWhenItDies",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "快速",
                ActivateCondition = "牺牲本角色",
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true, CanTargetSelf = true },
                Actions = new Array<EffectAction>
                {
                    new()
                    {
                        Verb = ActionVerb.GrantDeathTriggerUntilTurnEnd,
                        GrantedDeathTrigger = new EffectData
                        {
                            EffectId = "BQ071_GrantedReturnOnDeath",
                            CardText = "当该角色死亡时，将其横置移回原地区。",
                            TargetIsEventCard = true,
                            Forced = true,
                            Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = false },
                            Actions = new Array<EffectAction>
                            {
                                new()
                                {
                                    Verb = ActionVerb.MoveToZone,
                                    Args = new Array<string> { "目标", "争夺区", "正面", "死亡前控制者", "死亡地", "锁定死亡对象", "横置进场" },
                                },
                            },
                        },
                    },
                },
                CardText = "快速行动，牺牲老迈的考古学家：选择目标角色，本回合当该角色死亡时，将其移回场上，置于其之前所在的地区并横置。",
                FaqNote = "可以选择考古学家自身。支付牺牲代价后，所选目标因版本变化而丢失。",
            });
        });
    }
}
