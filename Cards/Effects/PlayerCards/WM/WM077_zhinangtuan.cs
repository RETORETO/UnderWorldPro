using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM077 智囊团（角色 / 人类·参谋 / 费用 2）。
    ///
    /// 卡文：时间标志1　行动，自智囊团上移除一个时间标志：从你的牌库中寻找一张策略、计划或阴谋牌，
    ///       将你的牌库洗牌，然后展示该牌并将其置于你的牌库顶。　行动，横置：目标计划推进2。
    ///
    /// 落地十问要点：
    ///  · 「时间标志1」＝`KeywordEffects.Marker("时间标志",1)`（进场强制触发放置，**不是**关键字）。
    ///  · 「自…移除一个时间标志」是**发动代价**⇒ `CounterCost`（入堆叠前支付；没有时间标志则不可发动），
    ///    不是结算内的 `RemoveCounter`。
    ///  · 「寻找一张…牌，洗牌，然后展示并置于牌库顶」＝`Search{"子类别:策略,计划,阴谋","牌库顶","展示"}`：
    ///    `牌库顶` 去向的实现是**先洗牌再落位**（DQ001 同款），与卡文顺序一致；
    ///    `展示` 让该牌公开（`RevealCardPublicly`）。
    ///  · 第三条「目标计划推进2」＝`AdvancePlan{2, "目标"}`（**WM077-3·2026-11-28 接入**）：
    ///    用户口径三条 —— ① 目标**不限本方**（`Target` 不写 `Friendly`，可推对手的计划）；
    ///    ② 推进**必须**满足卡面 `CanAdvance`（`ActionVerb.AdvancePlan` 的门禁，不满足则不留标志）；
    ///    ③ 放标志**必须**经 `CardManager.AddCounter` 以照常广播 `OnMarkerPlaced`。
    ///    它与标准行动 `TurnManager.AdvancePlan` 不是一回事：不收 1 点法力、不看行动权/行动阶段，
    ///    代价只是横置本角色（`ActivateCondition="横置本角色"`）。
    /// </summary>
    public static class WM077_zhinangtuan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM077_zhinangtuan", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 时间标志1
            var marker = KeywordEffects.Marker("时间标志", 1);
            marker.EffectId = "WM077_1_TimeMarker1";
            marker.RequireSourceVersionUnchanged = true;
            marker.CardText = "时间标志1";
            data.EffectDataList.Add(marker);

            // ② 行动，移除一个时间标志：检索策略/计划/阴谋牌 → 洗牌 → 展示 → 置于牌库顶
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM077_2_RemoveMarkerSearchToDeckTop",
                CardText = "行动，自智囊团上移除一个时间标志：从你的牌库中寻找一张策略、计划或阴谋牌，"
                         + "将你的牌库洗牌，然后展示该牌并将其置于你的牌库顶。",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "行动",
                CounterCost = new CounterCostSpec
                {
                    Markers = new Array<string> { "时间标志" },
                    Amount = 1,
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        Args = new Array<string> { "子类别:策略,计划,阴谋", "牌库顶", "展示" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "支付代价：从本卡上移除一个时间标志（没有则不可发动）。检索一张策略/计划/阴谋牌，"
                        + "洗牌后展示并置于你的牌库顶（不是置入手牌）。",
            });

            // ③ 行动，横置：目标计划推进2
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM077_3_TapAdvanceTargetPlan",
                CardText = "行动，横置：目标计划推进2。",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",   // 代价＝横置自身（卡文无数字费用）
                Cost = 0,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    // 「目标计划」＝结附在**秘社**上的「计划」附属。**不写 `Friendly`**：用户 2026-11-28 裁定
                    // 「目标不限本方」，卡文里的"本方"只用来限制本卡（智囊团）自身。
                    Kind = TargetKind.Attachment,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction>
                    {
                        TargetRestriction.StaticSubCategory,   // 「计划」（Param）
                        TargetRestriction.HostIsCouncil,       // 已结附于秘社（推进标志只在这类计划上有意义）
                    },
                    Param = "计划",
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.AdvancePlan,
                        Args = new Array<string> { "2", "目标" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "「推进 2」＝在目标计划上放两个推进标志（经 `CardManager.AddCounter` 收口，"
                        + "『达成推进 N 时』照常触发）。目标**不限本方**——可以推进对手的计划；"
                        + "但目标必须是**卡面声明「可推进」**的已结附计划，否则本动作不执行（不计半个标志）。"
                        + "推进是效果结算：不付 1 点法力、不占行动次数；代价只是横置本角色。",
            });
        }
    }
}
