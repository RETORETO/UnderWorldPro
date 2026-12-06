using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>十问记录见 JZ卡片制作批2；自动验证不代替人工验收。</summary>
    public static class JZ033_shirixingmo_Effects
    {
        public static void Register() => CardEffectFactory.Register("JZ033_shirixingmo", Build);
        private static void Build(PlayerCardData data)
        {
            data.ExtraCost = new ExtraCostSpec { Kind = ExtraCostKind.DynamicDiscount, DiscountExpr = "乘算:2:计数:已毁灭地区" };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ033_2_DamageDestroyedAreas", Timing = EffectTiming.EnterTrigger,
                CardText = "进场强制触发：对已毁灭地区上的所有角色造成一点伤害。",
                Forced = true, Target = new TargetSpec { Kind = TargetKind.Character, MassMode = MassMode.AllInArea, AllAreas = true, AreaMustBeDestroyed = true, NeedsSelection = false, CanTargetSelf = true },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.DealDamage, Args = new Array<string> { "1" } } },
            });
        }
    }
}
