using Godot.Collections;
using Script.Data.Effects;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ113_chanwu_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ113_chanwu", card =>
        {
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ113_2_NonAsset";
            card.EffectDataList.Add(nonAsset);
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ113_3_DuelAndOptionalCoreMove",
                Timing = EffectTiming.EnterTrigger,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.SecretDuel },
                    new() { Verb = ActionVerb.Move, Args = new Array<string> { "本方核心角色" },
                        RequirePredicate = "OwnCoreIsInPlay", Optional = true },
                },
                CardText = "进场触发：进行一次隐秘对抗。你可以将本方核心角色移动至本地区。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ113_4a_ScoredSecretDuelBonus",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.ScoreZone,
                ContinuousPrereq = "常驻",
                SecretDuelShownBonus = 1,
                CardText = "持续：若蝉屋在本方计分区中，在进行隐秘对抗时你所展示的牌获得+1。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ113_4b_ScoredSecretDuelWinInvokesCore",
                Timing = EffectTiming.ContinuousDirect,
                Scope = ZoneScope.ScoreZone,
                DirectKind = ContinuousDirectKind.SecretDuelWon,
                Condition = new EffectCondition { Predicate = "TriggerBySelf", PredicateAtTriggerOnly = true },
                Target = new TargetSpec { NeedsSelection = false },
                DirectAskPrompt = "蝉屋：你赢得了隐秘对抗，要发动一次【核心】能力吗？",
                Actions = new Array<EffectAction> { new() { Verb = ActionVerb.InvokeCoreAbility } },
                CardText = "若蝉屋在本方计分区中，在赢得隐秘对抗后你可以发动一次【核心】能力。",
            });
        });
    }
}
