using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG047_shishuizhenghouqun_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG047_shishuizhenghouqun", Build);

        private static void Build(PlayerCardData data)
        {

            data.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Area) };
            var withdraw = KeywordEffects.Withdraw();
            withdraw.EffectId = "XG047_1_Withdraw";
            withdraw.CardText = "撤回";
            data.EffectDataList.Add(withdraw);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG047_2_SkipResetAtAttachedArea",
                Timing = EffectTiming.Static,
                Scope = ZoneScope.AttachTarget,
                CardText = "持续：该地区上的所有角色和暗藏者略过重置步骤。",
                SkipAttachedAreaReset = true,
            });
        }
    }
}
