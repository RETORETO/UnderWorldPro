using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ081_diaolingshifuguai_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ081_diaolingshifuguai", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ081_2_MillAfterShownInSecretDuel",
                Timing = EffectTiming.OnSecretDuelEnded,
                Forced = true,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.MillTopToGraveyard, Args = new Array<string> { "1" } },
                },
                CardText = "在本次隐秘对抗后，将你牌库顶的一张牌置于本方墓地。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ081_3_GraveyardCharacterThenDestroyAttachment",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                Condition = new EffectCondition { Predicate = "GraveyardHasMatchingCard", Param = "类别:角色" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Attachment,
                    NeedsSelection = true,
                    MayOmitTargetWhenEmpty = true,
                },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.MoveToZone, Args = new Array<string> { "我方墓地:类别:角色", "牌库底", "正面", "自己" } },
                    new() { Verb = ActionVerb.Destroy, ThenDependent = true },
                },
                CardText = "进场触发：将你墓地中的一张角色牌置于你的牌库底，若你如此做，消灭目标附属。",
            });
        });
    }
}
