using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ037 穿刺公弗拉德三世（独有角色 / 吸血鬼 / 副名“龙之子” / 王座会 / 费用 7 / 蓝忠诚 2 / 调 1 / 战 2 / 势 2 / 先手战 1 / 先手势 1 / 防 3）。
    ///
    /// 卡文：**触发：当另一个本方吸血鬼角色进场时，该角色和穿刺公弗拉德三世饮血1。
    ///        行动1：若目标本方暗藏者的正面是吸血鬼角色，你可以令其现身，该能力每回合只能发动一次。**
    ///
    /// 落地十问要点（严格按 `BQ-R03` 裁定）：
    ///  · ① 能力①（`BQ037_1_OnOtherVampireEnterDrinkBlood`）：`Timing = EnterTriggerOther` ＋ `Scope = AreaZone`
    ///    ＋ `Forced = false` ＋ `EventCardExcludeSelf = true` ＋ `EventCardRelation = "本方"`
    ///    ＋ `EventCardRequiresFieldCharacter = true` ＋ `EventCardFilter = "子类别:吸血鬼"`
    ///    ＋ `ActionVerb.DrinkBlood{"1","事件卡和自身"}`：
    ///    另一本方正面吸血鬼角色进场（含正面打出、效果放置、暗藏现身）时触发，令该进场角色与弗拉德三世依次各饮血 1（串行防重）；
    ///    自身进场、敌方吸血鬼进场、非吸血鬼进场、暗藏派遣（非正面角色）均不触发；
    ///  · ② 能力②（`BQ037_2_UncoverFriendlyCovertVampire`，严格按 `BQ-R03` 裁定）：
    ///    `Timing = CharacterActivated` ＋ `Scope = AreaZone` ＋ `ActivateWindow = "行动"` ＋ `Cost = 1` ＋ `MaxUsesPerTurn = 1`
    ///    ＋ 目标 `TargetKind.Covert` ＋ `TargetRestriction.Friendly` ＋ `TargetRestriction.CovertFaceSubCategory("吸血鬼")`
    ///    （仅本方私密筛选正面为吸血鬼角色的本方暗藏者，不向对手泄露任何暗藏者信息）
    ///    ＋ `ActionVerb.Uncover{"目标"}`（`UncoverRequiresLoyalty = false`，结算免付费且免忠诚令其现身）。
    /// </summary>
    public static class BQ037_chuancigongfuladesanshi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ037_chuancigongfuladesanshi", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 触发：当另一个本方吸血鬼角色进场时，该角色和穿刺公弗拉德三世饮血1
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ037_1_OnOtherVampireEnterDrinkBlood",
                CardText = "触发：当另一个本方吸血鬼角色进场时，该角色和穿刺公弗拉德三世饮血1。",
                Timing = EffectTiming.EnterTriggerOther,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                EventCardExcludeSelf = true,
                EventCardRelation = "本方",
                EventCardRequiresFieldCharacter = true,
                EventCardFilter = "子类别:吸血鬼",
                TargetIsEventCard = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.DrinkBlood,
                        Args = new Array<string> { "1", "事件卡和自身" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "另一个本方正面吸血鬼角色进场时触发（自身进场、暗藏派遣或敌方吸血鬼不触发）；"
                        + "先令该进场吸血鬼饮血 1、再令弗拉德三世饮血 1，串行防重且各自带版本锁。",
            });

            // ② 行动1：若目标本方暗藏者的正面是吸血鬼角色，你可以令其现身，该能力每回合只能发动一次（BQ-R03 裁定）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ037_2_UncoverFriendlyCovertVampire",
                CardText = "行动1：若目标本方暗藏者的正面是吸血鬼角色，你可以令其现身，该能力每回合只能发动一次。",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "行动",
                Cost = 1,
                MaxUsesPerTurn = 1,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Covert,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction>
                    {
                        TargetRestriction.Friendly,
                        TargetRestriction.CovertFaceSubCategory,
                    },
                    Param = "吸血鬼",
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Uncover,
                        Args = new Array<string> { "目标" },
                        Optional = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "按 BQ-R03 裁定：目标候选仅限正面是吸血鬼角色的本方暗藏者（仅本方私密过滤，不向对手泄露信息）；"
                        + "结算时免付费且免忠诚令其现身，每回合限发动一次。",
            });
        }
    }
}
