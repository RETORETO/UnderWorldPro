using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ098_dakeha_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ098_dakeha", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ098_1_EndStepDuelAfterCouncilSeal",
                Timing = EffectTiming.OnTurnEnded,
                Scope = ZoneScope.AreaZone,
                Forced = true,
                Condition = new EffectCondition { Predicate = "OwnCouncilReceivedSealThisTurn" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.SecretDuel, Args = new Array<string> { "加成|对手||-1" } },
                },
                CardText = "结束阶段强制触发：若有卡牌于本回合中被封印在本方秘社上，进行一次隐秘对抗。本次隐秘对抗中敌方玩家所展示的牌获得-1。",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ098_2_PlaySelfFromSupportedSealHost",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.SealedZone,
                PlayPermissionZone = "封印区",
                PlayPermissionSelfOnly = true,
                PlayPermissionRequiresCharacterAttachmentOrOwnCouncil = true,
                CardText = "行动：若达｀克哈被封印在角色、附属或本方秘社上，你可以如同其在手上一般将其正面打出。",
            });
        }
    }
}
