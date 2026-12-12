using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ010 香港 —— 地区卡"赢取触发"效果。
    ///
    /// 卡文：赢取触发：每位玩家**可以**自他的牌库中寻找一张附属牌，同时展示并置于各自手中，然后洗牌。
    ///
    /// 实现：`Search{"类别:附属","手牌","同时展示","牌库","每位玩家","可以"}`
    ///  · `Args[0]="类别:附属"`：筛**卡类别**（`CardCategory.Attachment`）。
    ///    ⚠ 【2026-11-03·用户报障修复】原写作 `子类别:附属` —— 那是 `SubCategories`（人类/法术/书籍…），
    ///    而"附属"是**卡类别**，两者在卡表里互不相交 ⇒ 候选恒为 0 ⇒ 效果表现为"没有把卡加入手牌"
    ///    （走的是"未找到符合条件的牌 → 仍然洗牌"分支）。`DeckSearchFilter` 的字段对照表已写明：
    ///    `子类别:` 对 `SubCategories`，`类别:` 对 `CardCategory`。
    ///  · `Args[4]="每位玩家"`：每位玩家各自检索**自己的**牌库、自己挑、洗自己的牌库（逐位串行）；
    ///  · `Args[5]="可以"`：检索**可选**——客户端**提供取消**（`ForceChoice=false`），取消＝该玩家不取牌，
    ///    但卡文"然后洗牌"仍成立（照常洗牌）。⚠ 这是**逐位**可选：默认仍是强制检索（A53 口径不变），
    ///    只有当卡文明写"可以寻找"时才置 `Args[5]`；
    ///  · `Args[2]="同时展示"`：逐席私选，两席结束后先统一公开，再全部入手、各自洗牌。
    /// </summary>
    public static class DQ010_xianggang_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ010_xianggang", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ010_A_WinTriggerOptionalSearchAttachment",
                Timing = EffectTiming.AreaWinTrigger,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.None,
                    MassMode = MassMode.Single,
                    NeedsSelection = false,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        Args = new Array<string> { "类别:附属", "手牌", "同时展示", "牌库", "每位玩家", "可以" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "两席先各自私选附属，再同时展示、各自入手。放弃寻找的玩家仍洗牌。",
            });
        }
    }
}
