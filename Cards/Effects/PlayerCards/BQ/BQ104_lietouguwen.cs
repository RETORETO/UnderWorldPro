using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ104 猎头顾问（角色 / 人类·雇员 / 费用 3 / 中立）。
    /// 卡文：**公开
    ///        进场触发：从你的牌库中寻找一张印刷费用小于或等于3的雇员角色牌，展示后以暗藏者状态置于本地区，然后洗牌。**
    ///
    /// 实现要点：
    ///  ① 公开：`KeywordEffects.Public()`。
    ///  ② 进场触发：严格对照 JC032，`Search` 参数为
    ///     `{"费用<=3;子类别:雇员;类别:角色", "暗藏进场", "展示"}`（全牌库检索，不限牌库顶，展示后以暗藏者状态置于本地区并洗牌）。
    /// </summary>
    public static class BQ104_lietouguwen_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ104_lietouguwen", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 公开
            var pub = KeywordEffects.Public("BQ104_1_Public");
            pub.CardText = "公开";
            data.EffectDataList.Add(pub);

            // ② 进场触发：检索印刷费用 <= 3 的雇员角色牌，展示后暗藏置于本地区并洗牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ104_2_EnterSearchEmployeeCovert",
                CardText = "进场触发：从你的牌库中寻找一张印刷费用小于或等于3的雇员角色牌，展示后以暗藏者状态置于本地区，然后洗牌。",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        Args = new Array<string> { "费用<=3;子类别:雇员;类别:角色", "暗藏进场", "展示" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "按印刷费用 <= 3、子类别含「雇员」、类别为「角色」检索全牌库，展示后以暗藏者状态置于本地区并洗牌。",
            });
        }
    }
}
