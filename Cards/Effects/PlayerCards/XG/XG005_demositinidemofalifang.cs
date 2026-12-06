using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG005_demositinidemofalifang_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG005_demositinidemofalifang", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly) };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG005_3_SearchDemostini", Timing = EffectTiming.EnterTrigger, Scope = ZoneScope.AttachTarget,
                CardText = "进场触发：自你的牌库中寻找一张名为德莫斯提尼的角色牌，将其置于你的手中，然后洗牌。",
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Search, Args = new Array<string> { "类别:角色;独有卡名:德莫斯提尼", "手牌" } },
                },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG005_4_EnemyCharacterResetTax",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                EnemyCharacterResetTax = 1,
                CardText = "持续：敌方角色重置前，其操控者必须支付1，否则该角色不重置。",
            });
        }
    }
}
