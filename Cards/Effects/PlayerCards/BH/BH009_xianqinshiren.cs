using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH009 弦琴诗人（角色 / 人类·艺术家 / 猎魔人 / 费用 2 / 红忠诚 1 / 先手势力 1 / 防御 1）。
    ///
    /// 卡文：**非资产　进场触发：自你牌库顶的四张牌中寻找一张角色或装备牌，将该牌置于你的手中，将其余牌置于本方墓地。
    ///        若本地区有本方威名角色，改为寻找至多两张。**
    ///
    /// 落地十问要点：
    ///  · ①「非资产」＝ `KeywordEffects.NonAsset()`（`BH009_1_NonAsset`，手牌期生效，不可用于建立资产基础行动）；
    ///  · ②「进场触发：自你牌库顶的四张牌中寻找一张角色或装备牌，将该牌置于你的手中，将其余牌置于本方墓地。
    ///       若本地区有本方威名角色，改为寻找至多两张。」：
    ///      - `Timing = EffectTiming.EnterTrigger` ＋ `Forced = false`；
    ///      - 筛选：`DeckSearchFilter` 顶层跨字段 OR `"类别:角色|子类别:装备"`；
    ///      - 范围：`"牌库顶:4"`，附加 `"余牌置墓"`（不洗整库，未被取走的牌合批置入本方墓地，空匹配亦将全部 4 张置墓）；
    ///      - 条件分支：`Condition.Predicate = "Always"`（收集期恒收集），`BranchPredicate = "本地区有本方威名角色"`
    ///        （结算时判定本地区是否存在本方正面威名角色，覆盖固有威名与运行期授予威名）：
    ///        · 满足 ⇒ 主分支 `Actions`：`Args[6] = "至多2"`（寻找至多两张置手，余牌置墓）；
    ///        · 不满足 ⇒ `ElseBranch`：`Args[6] = ""`（寻找一张置手，余牌置墓）。
    /// </summary>
    public static class BH009_xianqinshiren_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH009_xianqinshiren", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BH009_1_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ② 进场触发：牌库顶 4 张寻角色或装备置手、余牌置墓；本地区有本方威名角色则改为至多 2 张
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH009_2_EnterSearchTop4RestToGrave",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Condition = new EffectCondition
                {
                    Predicate = "Always",
                    BranchPredicate = "本地区有本方威名角色",
                    ElseBranch = new Array<EffectAction>
                    {
                        new EffectAction
                        {
                            Verb = ActionVerb.Search,
                            Args = new Array<string>
                            {
                                "类别:角色|子类别:装备",
                                "手牌",
                                "余牌置墓",
                                "牌库顶:4",
                                "自己",
                                "",
                                "",
                            },
                        },
                    },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        Args = new Array<string>
                        {
                            "类别:角色|子类别:装备",
                            "手牌",
                            "余牌置墓",
                            "牌库顶:4",
                            "自己",
                            "",
                            "至多2",
                        },
                    },
                },
                Duration = "瞬时",
                CardText = "进场触发：自你牌库顶的四张牌中寻找一张角色或装备牌，将该牌置于你的手中，将其余牌置于本方墓地。若本地区有本方威名角色，改为寻找至多两张。",
                FaqNote = "牌库顶 4 张内按「类别:角色|子类别:装备」检索并置入手牌，其余未选中的牌置于本方墓地（不洗整库）；"
                        + "若结算时本地区有本方正面威名角色（含固有与运行期授予），改为寻找至多两张。",
            });
        }
    }
}
