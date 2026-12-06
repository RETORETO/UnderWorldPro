using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG028_weijinpinlinshishourongsuo_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG028_weijinpinlinshishourongsuo", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Area) };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG028_1_MillDuringPreparation", Scope = ZoneScope.AttachTarget,
                Timing = EffectTiming.OnTurnStarted,
                CardText = "准备阶段触发：将你的牌库顶牌置于墓地。",
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.MillTopToGraveyard } },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG028_2_ReturnCharacterAndUntap", Scope = ZoneScope.AttachTarget,
                Timing = EffectTiming.AttachmentActivated, ActivateWindow = "行动", Cost = 2, ActivateCondition = "横置本角色",
                CardText = "行动2，横置：将你墓地中的目标角色牌置于你的手中。若本方秘社上有【隐秘】，重置违禁品临时收容所。",
                Target = new TargetSpec { Kind = TargetKind.Graveyard, NeedsSelection = true,
                    Filter = "类别:角色", Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly } },
                ContinueWithoutLostTarget = true,
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.MoveToZone, Args = new Array<string> { "目标", "手牌" } },
                    new EffectAction { Verb = ActionVerb.Untap, Args = new Array<string> { "自身" },
                        RequireSourceVersionUnchanged = true, RequirePredicate = "CouncilMarkAtLeast", RequireParam = "隐秘,1" },
                },
            });
        }
    }
}
