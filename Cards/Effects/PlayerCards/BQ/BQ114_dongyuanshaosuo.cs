using Godot.Collections;
using Script.Data.Effects;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ114_dongyuanshaosuo_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ114_dongyuanshaosuo", card =>
        {
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ114_2_NonAsset";
            card.EffectDataList.Add(nonAsset);
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ114_3_RenownAndOptionalMoveCore",
                Timing = EffectTiming.EnterTrigger,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "名誉点", "1", "己方秘社" } },
                    new() { Verb = ActionVerb.Move, Args = new Array<string> { "本方核心角色" },
                        RequirePredicate = "OwnCoreIsInPlay", Optional = true },
                },
                CardText = "进场触发：你获得1【名誉点】，你可以将本方核心角色移动至本地区。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ114_4_CoreStatsFromScoreZone",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.ScoreZone,
                ContinuousPrereq = "常驻",
                IsAura = true, AuraKeyByEffect = true, AuraRelation = "双方", AuraTargetsOwnCore = true,
                ContinuousGrants = new Array<EffectGrant>
                {
                    new() { Kind = "Icon", Value = "黑眼" },
                    new() { Kind = "Attribute", Value = "调查" },
                    new() { Kind = "Icon", Value = "黑星" },
                    new() { Kind = "Attribute", Value = "势力" },
                    new() { Kind = "Attribute", Value = "防御" },
                },
                CardText = "持续：若冻原哨所在本方计分区中，本方核心角色获得［黑眼］［黑星］和+1防御力。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ114_4_CoreBladesPerRunawayFromScoreZone",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.ScoreZone,
                ContinuousPrereq = "常驻",
                IsAura = true, AuraKeyByEffect = true, AuraRelation = "双方", AuraTargetsOwnCore = true,
                AuraTargetScaleExpr = "本方核心所属秘社失控数",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new() { Kind = "Icon", Value = "黑刀" },
                    new() { Kind = "Attribute", Value = "战斗" },
                },
                CardText = "本方秘社上每有一个失控标志，其就额外获得［黑刀］。",
            });
        });
    }
}
