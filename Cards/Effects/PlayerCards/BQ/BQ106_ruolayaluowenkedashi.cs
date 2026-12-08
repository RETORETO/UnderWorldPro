using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ106_ruolayaluowenkedashi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ106_ruolayaluowenkedashi", Build);

        private static void Build(PlayerCardData data)
        {
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ106_1_NonAsset";
            data.EffectDataList.Add(nonAsset);
            var shield = KeywordEffects.Shield(1);
            shield.EffectId = "BQ106_2_Shield1";
            data.EffectDataList.Add(shield);
            data.EffectDataList.Add(GrantShield("BQ106_3a_SpellShield", EffectTiming.OnCardPlayed));
            data.EffectDataList.Add(GrantShield("BQ106_3b_DuelShield", EffectTiming.OnSecretDuelWon));
        }

        private static EffectData GrantShield(string id, EffectTiming timing) => new()
        {
            EffectId = id,
            CardText = timing == EffectTiming.OnCardPlayed
                ? "触发：当你打出一张法术牌时，在目标本方角色或暗藏者上放置一个护盾标志。"
                : "触发：当你赢得一次隐秘对抗时，在目标本方角色或暗藏者上放置一个护盾标志。",
            Timing = timing,
            EventCardFilter = timing == EffectTiming.OnCardPlayed ? "类别:事务;子类别:法术" : "",
            EventCardRelation = timing == EffectTiming.OnCardPlayed ? "本方" : "",
            Condition = new EffectCondition { Predicate = timing == EffectTiming.OnSecretDuelWon ? "WinnerIsSelf" : "Always" },
            Target = new TargetSpec
            {
                Kind = TargetKind.Character,
                KindAlt = TargetKind.Covert,
                NeedsSelection = true,
                CanTargetSelf = true,
                Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
            },
            Actions = new Array<EffectAction> { PlaceShield("目标") },
            Duration = "瞬时",
        };

        private static EffectAction PlaceShield(string recipient) => new()
        {
            Verb = ActionVerb.PlaceCounter,
            Args = new Array<string> { GameMarkers.Shield, "1", recipient },
        };
    }
}
