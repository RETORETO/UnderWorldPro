using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>十问记录见 JZ卡片制作批2；自动验证不代替人工验收。</summary>
    public static class JZ001_furuiyadi_Effects
    {
        public static void Register() => CardEffectFactory.Register("JZ001_furuiyadi", Build);
        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ001_1_EnemyTapPayFlicker", Timing = EffectTiming.OnTapped,
                CardText = "触发：每当一个敌方角色被横置时，你可以支付2，若你如此做，令目标本方法师角色闪烁。",
                EventCardFilter = "类别:角色;朝向:正面", EventCardRelation = "敌方", OptionalPayCost = 2,
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true, CanTargetSelf = true, Filter = "子类别:法师", Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly } },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Flicker } },
            });
        }
    }
}
