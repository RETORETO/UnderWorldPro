using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// 已实现领袖、仅本方手牌正面角色禁令及本方墓地死亡领域角色打出许可；费用及其他合法性仍由统一打出入口检查。
    /// 原语已接线，人工验收状态以逐效果台账为准。
    /// </summary>
    public static class JZ052_daweiqiermaihamude_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ052_daweiqiermaihamude", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ052_2_BlockHandCharacters", Timing = EffectTiming.Continuous,
                CardText = "持续：你不能从手牌中正面打出角色牌。", BlockOwnHandCharacterPlay = true,
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ052_3_DeathCharactersFromGrave", Timing = EffectTiming.Continuous,
                CardText = "持续：你可以从墓地中正面打出【死】领域的角色牌，就如同其在你手中一样。",
                PlayPermissionZone = "墓地", PlayPermissionFilter = "类别:角色;领域:死亡",
            });
            var leader = KeywordEffects.Leader();
            leader.EffectId = "JZ052_1_Leader";
            leader.CardText = "领袖";
            data.EffectDataList.Add(leader);
        }
    }
}
