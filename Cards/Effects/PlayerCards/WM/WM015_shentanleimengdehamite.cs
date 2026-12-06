using Script.Data.Cards;
using Script.Data.Effects;

namespace Cards.Effects.PlayerCards.WM
{
    public static class WM015_shentanleimengdehamite_Effects
    {
        public static void Register() => CardEffectFactory.Register("WM015_shentanleimengdehamite", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM015_1_UseStrengthIconsForContest",
                CardText = "持续：在对抗阶段，若本方秘社上没有【暴露】，则神探雷蒙德·哈米特上的所有［黑刀］能力图标可视作［黑眼］和［黑星］，所有［白刀］能力图标可视作［白眼］和［白星］。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                Condition = new EffectCondition { Predicate = "CouncilMarkEquals", Param = "暴露,0" },
                MayUseStrengthIconsInOtherContests = true,
            });
        }
    }
}
