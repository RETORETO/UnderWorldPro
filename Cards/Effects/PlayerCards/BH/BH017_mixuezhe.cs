using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH017 觅血者（角色 / 吸血鬼·猎手 / 王座会 / 费用 3 / 棕忠诚 1 / 鲜血领域 / 先手战 1 / 战 1 / 势 1 / 防 1 / 隐秘 +2）。
    ///
    /// 卡文（以 `BH017_mixuezhe.tres` 原文为准）：
    /// **隐秘：+2
    ///   现身触发：从游戏外寻找两张名为鲜血的牌，将这些牌置于本方墓地。**
    ///
    /// 落地要点（严格按 `BH-R03` 裁定 A）：
    ///  · `隐秘：+2` 由 `.tres` 的 `SecretValue = 2` 承载（台账对应行 `BH017-1` 为 `➖ 非效果`）；
    ///  · 现身触发（`BH017_1_UncoverCreateTwoBloodToGrave`）：
    ///      - `Timing = EffectTiming.UncoverTrigger` ＋ `Forced = false`；
    ///      - 动作 `CreateCardToGraveyard{"BQ040_xianxue", "2"}`：按真实实体卡模板 `BQ040_xianxue`（`鲜血`）无上限动态实例化 2 张，
    ///        拥有者为发动者，初始区标 `CardZone.Exiled` 后经正常入墓通道置入本方墓地并广播 `OnEnterGraveyard`。
    /// </summary>
    public static class BH017_mixuezhe_Effects
    {
        /// <summary>「鲜血」实体玩家卡模板 UID（`Cards/Data/PlayerCards/BQ/BQ040_xianxue.tres`）。</summary>
        public const string BloodCardTemplateUid = "BQ040_xianxue";

        public static void Register()
            => CardEffectFactory.Register("BH017_mixuezhe", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH017_1_UncoverCreateTwoBloodToGrave",
                Timing = EffectTiming.UncoverTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.CreateCardToGraveyard,
                        Args = new Array<string> { BloodCardTemplateUid, "2" },
                    },
                },
                Duration = "瞬时",
                CardText = "现身触发：从游戏外寻找两张名为鲜血的牌，将这些牌置于本方墓地。",
                FaqNote = "BH-R03 裁定 A：每次现身触发无上限按 `BQ040_xianxue`（鲜血）模板动态创建 2 张实体牌，拥有者为发动者，直接置入本方墓地并按正常墓地通道广播 `OnEnterGraveyard`。",
            });
        }
    }
}
