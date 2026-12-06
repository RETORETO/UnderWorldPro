using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ028 咒欲之门 效果（事务卡／方碑序列）。
    /// 卡文：行动：选择两项，你可以重复选择同一项：
    ///  · 将你牌库顶的六张牌置于你的墓地。
    ///  · 选择目标地区，将你墓地中印刷费用小于或等于2的目标角色牌放置进场，并置于该地区。
    ///  · 目标角色获得-1防御力直到回合结束。
    ///  · 抓一张牌。
    ///
    /// 实现（NP02-E 多模式 ＋ 每项一个子效果）：
    ///  · `ModePickCount = 2` ＋ `ModePickRepeatable = true`：**一次选两项、可重选同一条**
    ///    （用户 2026-11-21 Q6：选完第一项若该项要目标就先取目标，再选第二项）。
    ///  · 每项的"目标 + 动作"由 `EffectMode.Effect`（子效果）承载：
    ///    —— 因为 `EffectMode.Target` 只有**一格**，而第②项要"目标地区 ＋ 墓地里的目标角色牌"两个锁定目标。
    ///  · 子效果一律 `SequentialSlots = true`：结算时只判"必选槽已选/最少数量"，**不重判每个槽的 IsLegal**
    ///    ⇒ 某一项的目标在结算期丢失只让**该项**跳过，另一项照常（Q6 原话："其中一个丢目标不影响另一个"）。
    ///  · 第②项的落点走 `PutToArea`（先例 JC092 死灵召唤，同一形态：地区槽 ＋ 墓地卡槽）。
    ///
    /// 刻意不做的事：
    ///  · 不改 `StackEntry.ModeIndex` 的语义（它被堆叠区卡文显示／EffectDisplayText／秘密计划消费）；
    ///    多模式落点另存 `StackEntry.ModePicks`（下标 ＋ 按项目标）。
    ///  · 不把两项拆成两个堆叠条目：那样对手会获得两次响应窗口，且后选的会先结算（LIFO），
    ///    与"一张卡、按选择顺序结算"相反。
    /// </summary>
    public static class CQ028_zhouyuzhimen_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ028_zhouyuzhimen", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ028_PickTwo",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ModePickCount = 2,
                ModePickRepeatable = true,
                Duration = "瞬时",
                Modes = new Array<EffectMode>
                {
                    // ① 将你牌库顶的六张牌置于你的墓地（内部移动，不展示）
                    new EffectMode
                    {
                        Label = "将你牌库顶的六张牌置于你的墓地",
                        CardText = "将你牌库顶的六张牌置于你的墓地。",
                        Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                        Effect = new EffectData
                        {
                            EffectId = "CQ028_MODE1_Mill6",
                            Timing = EffectTiming.OnSorceryCast,
                            Duration = "瞬时",
                            Actions = new Array<EffectAction>
                            {
                                new EffectAction
                                {
                                    Verb = ActionVerb.MillTopToGraveyard,
                                    Args = new Array<string> { "6" },   // 缺省"自己"：你的牌库顶 → 你的墓地
                                },
                            },
                        },
                    },

                    // ② 选择目标地区，将你墓地中印刷费用≤2 的目标角色牌放置进场并置于该地区
                    new EffectMode
                    {
                        Label = "从墓地放置一个角色到你选择的地区",
                        CardText = "选择目标地区，将你墓地中印刷费用小于或等于2的目标角色牌放置进场，并置于该地区。",
                        Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                        Effect = new EffectData
                        {
                            EffectId = "CQ028_MODE2_ReviveFromGraveyard",
                            Timing = EffectTiming.OnSorceryCast,
                            Duration = "瞬时",
                            Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                            SequentialSlots = true,   // 只跑一遍动作序列；每个动作读自己的槽
                            TargetSlots = new Array<TargetSlot>
                            {
                                new TargetSlot
                                {
                                    Label = "目标地区",
                                    Hint = "将该角色牌放置进场并置于该地区",
                                    Optional = false,
                                    Spec = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
                                },
                                new TargetSlot
                                {
                                    Label = "你墓地中的角色牌（印刷费用≤2）",
                                    Optional = false,
                                    Spec = new TargetSpec
                                    {
                                        Kind = TargetKind.Graveyard,
                                        NeedsSelection = true,
                                        Filter = "类别:角色;费用<=2",
                                        Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                                    },
                                },
                            },
                            // `MinChosenSlots` 只计**卡槽**（地区槽不计）⇒ 两个必选槽但只有 1 个卡目标
                            MinChosenSlots = 1,
                            // 正面进场（卡文没说暗藏）；落点由地区槽给出，卡由槽2给出
                            Actions = new Array<EffectAction>
                            {
                                new EffectAction
                                {
                                    Verb = ActionVerb.PutToArea,
                                    Args = new Array<string> { "正面" },
                                    TargetSlot = 2,
                                },
                            },
                        },
                    },

                    // ③ 目标角色获得 -1 防御力直到回合结束
                    new EffectMode
                    {
                        Label = "目标角色获得-1防御力直到回合结束",
                        CardText = "目标角色获得-1防御力直到回合结束。",
                        Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                        Effect = new EffectData
                        {
                            EffectId = "CQ028_MODE3_Weaken1",
                            Timing = EffectTiming.OnSorceryCast,
                            Duration = "直到回合结束",
                            Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                            SequentialSlots = true,
                            TargetSlots = new Array<TargetSlot>
                            {
                                new TargetSlot
                                {
                                    Label = "目标角色",
                                    Optional = false,
                                    Spec = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true },
                                },
                            },
                            MinChosenSlots = 1,
                            Actions = new Array<EffectAction>
                            {
                                new EffectAction
                                {
                                    Verb = ActionVerb.Gain,
                                    Args = new Array<string> { "防御", "-1", "目标" },
                                    TargetSlot = 1,
                                },
                            },
                        },
                    },

                    // ④ 抓一张牌
                    new EffectMode
                    {
                        Label = "抓一张牌",
                        CardText = "抓一张牌。",
                        Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                        Effect = new EffectData
                        {
                            EffectId = "CQ028_MODE4_Draw1",
                            Timing = EffectTiming.OnSorceryCast,
                            Duration = "瞬时",
                            Actions = new Array<EffectAction>
                            {
                                new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                            },
                        },
                    },
                },
                FaqNote = "选两项、可重复选同一条；两项按选择顺序结算，其中一项目标丢失不影响另一项。"
                          + "第②项在入堆叠时锁定『地区 + 墓地角色牌』两个目标（与 JC092 同形）。",
            });
        }
    }
}
