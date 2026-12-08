using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH029_yitizhiyuanzu_Effects
    {
        public static void Register() => CardEffectFactory.Register("BH029_yitizhiyuanzu", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BH029_1_Spirit",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousGrants = new Array<EffectGrant>
                {
                    new() { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
                CardText = "灵体",
            });

            var shield = KeywordEffects.Shield(1);
            shield.EffectId = "BH029_2_SecretShield";
            shield.Condition = new EffectCondition { Predicate = "CouncilMarkAtLeast", Param = "隐秘,1" };
            shield.CardText = "【隐秘】护盾1";
            card.EffectDataList.Add(shield);

            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BH029_3_LockEnemyPowerAndRenown",
                Timing = EffectTiming.OnMarkerPlaced,
                Scope = ZoneScope.AreaZone,
                EventCardRelation = "敌方",
                EventCardMustBeCharacterOrCovert = true,
                RequiredPlacedMarkerNames = GameMarkers.Lock + ",锁定标记",
                RequireMarkerPlacedByController = true,
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.PlaceToken, Args = new Array<string> { "势力标志", "1" } },
                    new() { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "名誉点", "1", "己方秘社" } },
                },
                CardText = "触发：当你在一个敌方角色或暗藏者上放置锁定标志时，在本地区上放置一个本方势力标志。你获得1【名誉点】。",
            });

            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BH029_4_PayRenownInvokeCore",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "行动",
                RenownCost = 2,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction> { new() { Verb = ActionVerb.InvokeCoreAbility } },
                CardText = "行动，支付2【名誉点】：发动一次【核心】能力。",
            });
        });
    }
}
