using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ027 血畜（角色 / 吸血鬼·奴仆 / 王座会 / 费用 1 / 蓝忠诚 1 / 隐秘 +2 / 战 1 / 防 1）。
    ///
    /// 卡文：**隐秘：+2，在本次隐秘对抗后，目标本方吸血鬼饮血1。
    ///        快速行动：牺牲血畜：目标吸血鬼饮血1（将一张本方墓地中或封印在本方秘社上，名为鲜血的牌放置进场并结附于该角色上）。**
    ///
    /// 落地十问要点：
    ///  · `隐秘：+2` 由 `.tres` `SecretValue = 2` 承载（非效果条目）；
    ///  · ① 隐秘后置触发（`BQ027_2_AfterSecretDuelDrinkBlood`）：`Timing = OnSecretDuelEnded` ＋ `Forced = false`
    ///    （仅本卡作为本次隐秘对抗展示牌参与时收集，含平手）＋ 目标 `Character + Friendly + CurrentSubCategory("吸血鬼")`
    ///    ＋ `ActionVerb.DrinkBlood{"1","目标"}`；
    ///  · ② 快速行动（`BQ027_3_QuickSacrificeDrinkBlood`）：`Timing = CharacterActivated` ＋ `Scope = AreaZone`
    ///    ＋ `ActivateWindow = "快速"` ＋ `ActivateCondition = "牺牲本角色"` ＋ `Cost = 0`
    ///    ＋ 目标 `Character + CurrentSubCategory("吸血鬼")`（**不限本方**，但 `CanTargetSelf = false` 排除将被牺牲的自身）
    ///    ＋ `ActionVerb.DrinkBlood{"1","目标"}`。
    /// </summary>
    public static class BQ027_xuechu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ027_xuechu", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 隐秘后置触发：在本次隐秘对抗后，目标本方吸血鬼饮血1
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ027_2_AfterSecretDuelDrinkBlood",
                CardText = "在本次隐秘对抗后，目标本方吸血鬼饮血1。",
                Timing = EffectTiming.OnSecretDuelEnded,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction>
                    {
                        TargetRestriction.Friendly,
                        TargetRestriction.CurrentSubCategory,
                    },
                    Param = "吸血鬼",
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.DrinkBlood,
                        Args = new Array<string> { "1", "目标" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "仅当血畜作为展示牌参与了本次隐秘对抗时收集（含平手）；入堆叠前指定目标本方吸血鬼角色，结算时令其饮血 1。",
            });

            // ② 快速行动，牺牲血畜：目标吸血鬼饮血1
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ027_3_QuickSacrificeDrinkBlood",
                CardText = "快速行动：牺牲血畜：目标吸血鬼饮血1（将一张本方墓地中或封印在本方秘社上，名为鲜血的牌放置进场并结附于该角色上）。",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "快速",
                ActivateCondition = "牺牲本角色",
                Cost = 0,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    CanTargetSelf = false,
                    Restrictions = new Array<TargetRestriction>
                    {
                        TargetRestriction.CurrentSubCategory,
                    },
                    Param = "吸血鬼",
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.DrinkBlood,
                        Args = new Array<string> { "1", "目标" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "快速行动：牺牲血畜作为发动代价，指定场上任意目标吸血鬼角色（不限本方，排除自身），令其饮血 1（鲜血来自发动者墓地或本方秘社封印区）。",
            });
        }
    }
}
