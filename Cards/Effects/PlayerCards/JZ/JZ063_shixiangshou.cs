using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>十问记录见 JZ卡片制作批2；自动验证不代替人工验收。</summary>
    public static class JZ063_shixiangshou_Effects
    {
        public static void Register() => CardEffectFactory.Register("JZ063_shixiangshou", Build);
        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ063_1_TapLocalEyes", Timing = EffectTiming.EnterTrigger,
                CardText = "进场触发：横置本地区上具有黑眼或白眼能力图标的目标角色。",
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true, CanTargetSelf = true, IsLocalZone = true, StructuredFilter = true, Filter = "实际图标:黑眼,白眼" },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Tap } },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ063_2_PlayWhileSealed", Timing = EffectTiming.Continuous,
                CardText = "持续：若噬想兽被封印中，你可以如同其在手上一样将其正面打出。",
                Scope = ZoneScope.SealedZone, PlayPermissionZone = "封印区", PlayPermissionSelfOnly = true, Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> {  },
            });
        }
    }
}
