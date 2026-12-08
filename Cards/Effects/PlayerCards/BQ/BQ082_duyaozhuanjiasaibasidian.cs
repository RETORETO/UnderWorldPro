using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ082_duyaozhuanjiasaibasidian_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ082_duyaozhuanjiasaibasidian", card =>
        {
            var exposed = KeywordEffects.Public("BQ082_1_ExposedPublic");
            exposed.CardText = "【暴露】公开";
            exposed.PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.CouncilMark, Param = CouncilMarks.Exposed, Amount = 1 };
            card.EffectDataList.Add(exposed);
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ082_2_EnterDuelPlusTwoThenReviveIfWon",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                ContinueWithoutLostTarget = true,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Graveyard,
                    NeedsSelection = true,
                    Filter = "类别:角色",
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                    MayOmitTargetWhenEmpty = true,
                },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.NextSecretDuelBonus, Args = new Array<string> { "2" } },
                    new() { Verb = ActionVerb.SecretDuel },
                    new()
                    {
                        Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "目标", "争夺区", "正面", "", "本地区", "锁定墓地对象", "横置进场" },
                        RequirePredicate = "WonSecretDuelInThisEffect",
                    },
                },
                CardText = "进场触发：进行一次隐秘对抗。本次隐秘对抗中你所展示的牌获得+2。若你赢得本次隐秘对抗，将你墓地中的目标角色牌横置放置进场，并置于本地区。",
            });
        });
    }
}
