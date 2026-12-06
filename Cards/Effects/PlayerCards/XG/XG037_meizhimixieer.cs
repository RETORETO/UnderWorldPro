using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG037_meizhimixieer_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG037_meizhimixieer", Build);

        private static void Build(PlayerCardData data)
        {
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "XG037_2_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);
        }
    }
}
