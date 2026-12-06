using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG030_qiaozhipazuohuanxiangdashi_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG030_qiaozhipazuohuanxiangdashi", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG030_1_TapEnemySealHost", Timing = EffectTiming.OnSealedOther, Scope = ZoneScope.AreaZone,
                CardText = "触发：当一张本方卡牌被封印在敌方角色上时，横置该角色。",
                EventCardRelation = "本方",
                SealedHostKind = TargetKind.Character, SealedHostRelation = "敌方",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Tap, Args = new Array<string> { "封印宿主" } } },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG030_2_SealFirstDuelCard", Timing = EffectTiming.OnFirstSecretDuelEnded, Scope = ZoneScope.AreaZone,
                CardText = "触发：当每回合的首次隐秘对抗结束时，将本方此次展示的牌从牌库封印在目标角色上。",
                EventCardRelation = "本方",
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true, CanTargetSelf = true },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Seal, Args = new Array<string> { "触发卡", "目标" } },
                },
            });
        }
    }
}
