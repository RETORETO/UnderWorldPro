using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ099_younianbimengjushou_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ099_younianbimengjushou", Build);

        private static void Build(PlayerCardData data)
        {
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ099_1_NonAsset";
            data.EffectDataList.Add(nonAsset);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ099_2_Rumor",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousGrants = new Array<EffectGrant> { new() { Kind = "Keyword", Value = FamousKeywordRule.Keyword, Amount = 1 } },
                CardText = "传闻",
            });
            var confusion = KeywordEffects.Confusion();
            confusion.EffectId = "BQ099_3_Confusion";
            data.EffectDataList.Add(confusion);
            var shield = KeywordEffects.Shield(1);
            shield.EffectId = "BQ099_4_Shield1";
            data.EffectDataList.Add(shield);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ099_5_PreventTermination",
                Timing = EffectTiming.Static,
                PreventStackTermination = true,
                CardText = "幼年比蒙巨兽不能被终止。",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ099_6_SkipLocalInvestigation",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                StaticEffects = new Array<StaticEffect> { new() { Kind = StaticKind.SkipAreaCombat, Param = "调查" } },
                CardText = "持续：本地区略过调查对抗步骤。",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ099_7_LocalCovertsGainSlow",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                IsAura = true,
                AuraCovertOnly = true,
                AuraLocalZoneOnly = true,
                AuraRelation = "双方",
                ContinuousGrants = new Array<EffectGrant> { new() { Kind = "Keyword", Value = SlowKeywordRule.Keyword, Amount = 1 } },
                CardText = "持续：本地区的暗藏者获得迟缓。",
            });
        }
    }
}
