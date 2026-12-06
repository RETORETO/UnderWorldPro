using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG004_zhanduanyinguo_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG004_zhanduanyinguo", Build);

        private static void Build(PlayerCardData data)
        {
            var keyword = KeywordEffects.NonAsset();
            keyword.EffectId = "XG004_1_NonAsset";
            keyword.CardText = "非资产";
            data.EffectDataList.Add(keyword);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG004_2_DuelThenTerminate",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,
                CardText = "快速行动：进行一次隐秘对抗。然后若你的隐秘等级高于敌方玩家，终止堆叠中的目标角色牌。",
                ContinueWithoutLostTarget = true,
                Target = new TargetSpec { Kind = TargetKind.StackCard, NeedsSelection = true, Filter = "类别:角色" },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.SecretDuel },
                    new EffectAction
                    {
                        Verb = ActionVerb.TerminateStackPlay,
                        Args = new Array<string> { "目标" },
                        ThenDependent = true,
                        RequirePredicate = "隐秘等级高于对手",
                    },
                },
            });
        }
    }
}
