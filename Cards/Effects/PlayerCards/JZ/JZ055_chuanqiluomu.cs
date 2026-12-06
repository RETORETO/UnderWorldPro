using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>十问记录见 JZ卡片制作批2；自动验证不代替人工验收。</summary>
    public static class JZ055_chuanqiluomu_Effects
    {
        public static void Register() => CardEffectFactory.Register("JZ055_chuanqiluomu", Build);
        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Character, TargetRestriction.UniqueCard) };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ055_2_DestroyUnique", Timing = EffectTiming.OnSorceryCast,
                CardText = "传奇落幕不能被响应。快速行动：消灭目标独有角色。",
                PlayTiming = PlayTiming.Response, CannotBeRespondedTo = true, Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true, CanTargetSelf = true, Restrictions = new Array<TargetRestriction> { TargetRestriction.UniqueCard } },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Destroy } },
            });
        }
    }
}
