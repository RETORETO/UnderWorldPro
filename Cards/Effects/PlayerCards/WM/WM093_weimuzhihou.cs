using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    public static class WM093_weimuzhihou_Effects
    {
        public static void Register() => CardEffectFactory.Register("WM093_weimuzhihou", Build);
        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly) };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM093_1_DuelBothSides", Timing = EffectTiming.AttachmentActivated,
                Cost = 2, ActivateCondition = "横置本角色", ActivateWindow = "行动", ActivatableByBothSides = true,
                CardText = "行动2，横置：进行一次隐秘对抗。双方玩家都可以发动本能力。",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.SecretDuel } },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM093_2_DeployByCouncilMarks", Timing = EffectTiming.Continuous,
                CardText = "持续：若其秘社上有【暴露】【暴露】，该玩家不能进行秘密派遣行动。若其秘社上有【隐秘】【隐秘】，该玩家进行秘密派遣行动的费用减少1。",
                DeployBlockedAtExposed = 2, DeployDiscountAtSecret = 2,
            });
        }
    }
}
