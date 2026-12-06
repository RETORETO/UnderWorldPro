using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH019 幽影少女阿黛尔（独有角色 / 吸血鬼 / 王座会 / 费用 5 / 蓝忠诚 1 / 调 2 / 势 1 / 防 1）。
    ///
    /// 卡文：**额外费用：牺牲任意数量名为鲜血的附属。你每牺牲一个鲜血，幽影少女阿黛尔的所需费用减少2。
    ///        死亡触发：至多两个目标本方吸血鬼角色饮血1。**
    ///
    /// 落地十问要点：
    ///  · ① 额外费用：`ExtraCostKind.SacrificeMany` ＋ `Mandatory = false` ＋ `SacrificeCount = 0`
    ///    ＋ `DiscountPerSacrifice = 2` ＋ `SacrificeCostSpec{ RequireAttachment = true, CardName = "鲜血" }`：
    ///    仅可牺牲本方附属区名为「鲜血」的附属（兼容 `BQ040_xianxue` 与 `XQ014_xianxue`），每牺牲 1 张所需费用 -2（最低 0），
    ///    可牺牲 0 张全额支付打出；
    ///  · ② 死亡触发：`Timing = OnCardDied` ＋ `Scope = AreaZone` ＋ `Forced = false` ＋ `SequentialSlots = true`
    ///    ＋ `MinChosenSlots = 0` ＋ 两个 `Optional = true` 的本方吸血鬼角色目标槽（`TargetKind.Character` ＋ `Friendly`
    ///    ＋ `CurrentSubCategory("吸血鬼")`）＋ `ActionVerb.DrinkBlood{"1","所有槽"}`：
    ///    入堆叠前选定 0..2 个不同目标本方吸血鬼并锁定各自版本号；结算时按序逐目标饮血 1，串行防重保证同一张「鲜血」不被两目标重复抢用。
    /// </summary>
    public static class BH019_youyingshaonvadaier_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH019_youyingshaonvadaier", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 额外费用：牺牲任意数量名为鲜血的附属，每牺牲 1 个所需费用减少 2
            data.ExtraCost = new ExtraCostSpec
            {
                Kind = ExtraCostKind.SacrificeMany,
                Mandatory = false,
                SacrificeCount = 0,
                DiscountPerSacrifice = 2,
                Sacrifice = new SacrificeCostSpec
                {
                    RequireAttachment = true,
                    CardName = "鲜血",
                },
            };

            // ② 死亡触发：至多两个目标本方吸血鬼角色饮血1
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH019_2_DeathTwoVampiresDrinkBlood",
                CardText = "死亡触发：至多两个目标本方吸血鬼角色饮血1。",
                Timing = EffectTiming.OnCardDied,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                SequentialSlots = true,
                MinChosenSlots = 0,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                TargetSlots = new Array<TargetSlot>
                {
                    new TargetSlot
                    {
                        Label = "目标本方吸血鬼角色（第 1 个，可留空）",
                        Optional = true,
                        Spec = new TargetSpec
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
                    },
                    new TargetSlot
                    {
                        Label = "目标本方吸血鬼角色（第 2 个，可留空）",
                        Optional = true,
                        Spec = new TargetSpec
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
                    },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.DrinkBlood,
                        Args = new Array<string> { "1", "所有槽" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "死亡触发：在入堆叠前指定至多两个不同目标本方吸血鬼角色（可 0/1/2 个）并锁定版本号；"
                        + "结算时依次各饮血 1，实时重算剩余「鲜血」来源并防重，绝不重复抢用同一张鲜血。",
            });
        }
    }
}
