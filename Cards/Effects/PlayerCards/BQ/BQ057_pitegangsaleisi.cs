using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ057_pitegangsaleisi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ057_pitegangsaleisi", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(KeywordEffects.Public("BQ057_1_Public"));
            var withdraw = KeywordEffects.Withdraw();
            withdraw.EffectId = "BQ057_2_Withdraw";
            data.EffectDataList.Add(withdraw);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ057_3_DrawUnlessEnemyPays",
                CardText = "触发：当敌方玩家打出一张附属牌时，除非他额外支付2，否则你可以抓一张牌。",
                Timing = EffectTiming.OnCardPlayed,
                Scope = ZoneScope.AreaZone,
                EventCardRelation = "敌方",
                EventCardFilter = "类别:附属",
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.PayToPreventFollowup, Args = new Array<string> { "2" } },
                    new() { Verb = ActionVerb.Draw, Args = new Array<string> { "1" }, Optional = true, ThenDependent = true },
                },
                Duration = "瞬时",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ057_4_AssetEntry",
                CardText = "资产区行动，支付3【名誉点】：将皮特·冈萨雷斯从本方资产区放置进场并置于目标地区。",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AssetZone,
                ActivateWindow = "行动",
                RenownCost = 3,
                NeedsAreaTarget = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                RequireSourceVersionUnchanged = true,
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.MoveToZone, Args = new Array<string> { "自身", "争夺区", "正面", "自己" } },
                },
                Duration = "瞬时",
            });
        }
    }
}
