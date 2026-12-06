using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ021 获取装备（事务，战术，猎魔人，费用 1，绿，隐秘：+3）。
    /// 卡文：
    ///   隐秘：+3（由 .tres SecretValue = 3 表达，非效果条目）
    ///   非资产
    ///   行动：从你的牌库中寻找一张装备、武器或状态附属牌，展示该牌后置于你的手中，然后洗牌。
    /// </summary>
    public static class BQ021_huoquzhuangbei_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ021_huoquzhuangbei", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ021_1_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ② 行动：从牌库中寻找一张装备、武器或状态附属牌，展示后置于手中，然后洗牌。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ021_2_SearchEquipmentWeaponOrStatus",
                CardText = "行动：从你的牌库中寻找一张装备、武器或状态附属牌，展示该牌后置于你的手中，然后洗牌。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                Forced = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        // DeckSearchFilter 语法：';' 为 AND，',' 为同字段 OR
                        Args = new Array<string> { "类别:附属;子类别:装备,武器,状态", "手牌", "展示" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "检索对象必须同时为附属卡且具备「装备」「武器」「状态」任一子类别；先展示再加入手牌并洗牌。",
            });
        }
    }
}
