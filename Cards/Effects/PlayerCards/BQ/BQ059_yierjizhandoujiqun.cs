using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ059_yierjizhandoujiqun_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ059_yierjizhandoujiqun", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(KeywordEffects.Public("BQ059_1_Public"));
            var kill = KeywordEffects.Kill(4);
            kill.EffectId = "BQ059_2_Kill4";
            data.EffectDataList.Add(kill);
            var guard = KeywordEffects.Guard(4);
            guard.EffectId = "BQ059_3_Guard4";
            data.EffectDataList.Add(guard);
            var shield = KeywordEffects.Shield(2);
            shield.EffectId = "BQ059_Shield2";
            data.EffectDataList.Add(shield);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ059_4_RecruitByPrintedCost",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速",
                ActivateCondition = "横置本角色",
                VariableManaCost = true,
                ValueExpr = "代价数量",
                AllowZeroValue = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new()
                    {
                        Verb = ActionVerb.Search,
                        Args = new Array<string> { "类别:角色;子类别:士兵,工程师,机械;费用=$X", "进场" },
                    },
                },
                CardText = "快速行动X，横置：从你的牌库中寻找一张印刷费用为X的士兵、工程师或机械角色牌，将其放置进场并置于本地区，然后洗牌。",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ059_5_LocalFriendlyWithdraw",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                IsAura = true,
                AuraRelation = "本方",
                AuraLocalZoneOnly = true,
                AuraIncludesSelf = true,
                ContinuousGrants = new Array<EffectGrant>
                {
                    new() { Kind = "Keyword", Value = "撤回", Amount = 1 },
                },
                CardText = "持续：本地区的所有本方角色获得撤回。",
            });
        }
    }
}
