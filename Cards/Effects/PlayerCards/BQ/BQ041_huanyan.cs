using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ041_huanyan_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ041_huanyan", card =>
        {
            card.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Area) };
            var withdraw = KeywordEffects.Withdraw();
            withdraw.EffectId = "BQ041_1_Withdraw";
            withdraw.Scope = ZoneScope.AttachTarget;
            card.EffectDataList.Add(withdraw);
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ041_2_LocalBloodAttachmentUnlessEnemyPays",
                Timing = EffectTiming.OnAttached,
                Scope = ZoneScope.AttachTarget,
                Forced = false,
                EventCardFilter = "名称:鲜血",
                AttachHostKind = TargetKind.Character,
                AttachHostRelation = "本方",
                AttachHostMustBeInSourceArea = true,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Player,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Enemy },
                },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.PayToPreventFollowup, Args = new Array<string> { "2", "目标玩家" } },
                    new() { Verb = ActionVerb.Discard, Args = new Array<string> { "1", "目标玩家", "自选" }, ThenDependent = true },
                },
                CardText = "每当一个名为鲜血的附属结附于本地区的本方角色上时，除非目标敌方玩家支付2，否则令其弃一张手牌。",
            });
        });
    }
}
