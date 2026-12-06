using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG034_xuezhongyunsheng_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG034_xuezhongyunsheng", Build);

        private static void Build(PlayerCardData data)
        {
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "XG034_1_NonAssetIfExposed";
            nonAsset.CardText = "【暴露】非资产";
            nonAsset.PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.CouncilMark, Param = "暴露", Amount = 1 };
            data.EffectDataList.Add(nonAsset);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG034_2_SearchDreams", Timing = EffectTiming.OnSorceryCast,
                CardText = "行动：自你牌库顶的十张牌中寻找任意数量的梦魇牌，将这些牌展示后置于你的手中，然后将其余的牌洗回牌库。",
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Search, PauseForConfirm = true, Args = new Array<string>
                        { "子类别:梦魇", "手牌", "展示", "牌库顶:10", "自己", "", "任意数量" } },
                },
            });
        }
    }
}
