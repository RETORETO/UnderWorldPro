using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ069_zhongxinliequan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ069_zhongxinliequan", Build);

        private static void Build(PlayerCardData data)
        {
            var noEquipment = KeywordEffects.CannotBeAttached();
            noEquipment.EffectId = "BQ069_1_CannotBeEquipped";
            noEquipment.CardText = "不能被装备结附";
            data.EffectDataList.Add(noEquipment);
            var guard = KeywordEffects.Guard(1);
            guard.EffectId = "BQ069_2_Guard1";
            data.EffectDataList.Add(guard);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ069_3_ProtectFriendlyCharacter",
                CardText = "快速行动1，横置，牺牲忠心猎犬：若堆叠中的目标卡牌或能力以本方角色为目标，则终止之。",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "快速",
                Cost = 1,
                ActivateCondition = "横置本角色,牺牲本角色",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                TargetPendingEntryAimingAtFriendlyCharacter = true,
                Actions = new Array<EffectAction> { new() { Verb = ActionVerb.TerminateSelectedStackEntry } },
                Duration = "瞬时",
            });
        }
    }
}
