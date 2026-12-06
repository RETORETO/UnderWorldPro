using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// 已实现结附本方秘社；在场期间，本方宿主角色的死亡触发额外入栈一次。
    /// 原语已接线，人工验收状态以逐效果台账为准。
    /// </summary>
    public static class JZ038_yishidiaoxiang_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ038_yishidiaoxiang", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ038_2_AdditionalHostDeath", Timing = EffectTiming.Continuous,
                CardText = "触发：每当一个本方宿主角色死亡时，其死亡触发能力额外触发一次。",
                ExtraDeathTriggerFilter = "类别:角色;子类别:宿主",
            });
            // 结附目标＝本方秘社（卡级结附合法性，不是效果行）
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };
        }
    }
}
