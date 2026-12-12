using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG024_jijingdeshangu_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG024_jijingdeshangu", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Attachment) };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG024_2_DrawIfSecret", Timing = EffectTiming.EnterTrigger, Scope = ZoneScope.AttachTarget,
                CardText = "进场触发：若本方秘社上有【隐秘】，抓一张牌。",
                Condition = new EffectCondition { Predicate = "CouncilMarkAtLeast", Param = $"{CouncilMarks.Secret},1", PredicateAtTriggerOnly = true },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } } },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG024_3_SuppressHostAbilities", Timing = EffectTiming.Continuous, Scope = ZoneScope.AttachTarget,
                CardText = "持续：受此结附的附属，失去所有持续、触发和行动能力。",
                TextBlank = true,
                DomainSuppression = new DomainSuppressionSpec { Victim = DomainSuppressionVictim.AttachedHost, PreserveDomains = true },
            });
        }
    }
}
