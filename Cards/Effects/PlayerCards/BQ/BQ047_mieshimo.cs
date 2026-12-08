using Godot.Collections;
using Script.Data.Effects;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ047_mieshimo_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ047_mieshimo", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ047_2a_Famous",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new() { Kind = "Keyword", Value = FamousKeywordRule.Keyword, Amount = 1 },
                },
                CardText = "传闻",
            });
            var kill = KeywordEffects.Kill(1);
            kill.EffectId = "BQ047_2b_KillOne";
            card.EffectDataList.Add(kill);
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ047_3_DestroyAreaAndSacrificeAssetsForDoomsdayClock",
                Timing = EffectTiming.EnterTrigger,
                Forced = true,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.DestroyArea, Args = new Array<string> { "本地区" } },
                    new() { Verb = ActionVerb.EachPlayerSacrificeAssetBatch, Args = new Array<string> { "4" },
                        RequirePredicate = "秘社是", RequireParam = "末日钟" },
                },
                CardText = "进场强制触发：毁灭本地区。若本方秘社为末日钟，则每位玩家各牺牲四个资产。",
            });
        });
    }
}
