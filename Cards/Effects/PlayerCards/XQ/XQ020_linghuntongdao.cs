using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ020 灵魂通道 效果（事务卡，法术/生命，鸣钟教派，费用 2）。
    /// 卡文：**行动：将目标角色或附属上的所有指示物标志，
    ///       移动到另一个由相同玩家操控的目标角色或附属上。**
    ///
    /// 实现（多目标双卡槽 + 新动词）：
    ///  · 槽 0「目标角色或附属」＝ `Kind=Character` + `KindAlt=Attachment`（OR 大类），必选；
    ///  · 槽 1「另一个由相同玩家操控的角色或附属」＝ 同款大类 ＋ **`SameControllerAsSlot = 0`**（本批新增：
    ///    卡文"由**相同玩家**操控"表达不了成 `Friendly/Enemy`——那是"相对来源的方向"，而这里约束的是
    ///    "与槽 0 同一控制者"，与施术者是谁无关）＋ **`ReferenceOnly = true`**（它只是**目的地**，
    ///    不对它单独跑动作序列；`ChosenExecCardUids` 会把它排除，动作只对槽 0 执行一次）；
    ///  · 动作 `MoveAllCounters{"目标","2"}`（本批新增）：把槽 0 那张卡上的**全部类别**标志整组搬到槽 1。
    ///
    /// 与 `CopyCounter` 的分工：那条是**同一张卡**补一个同类别标志，本条是**跨卡整组移走**（卡文"所有"）。
    /// 「另一个」由"同一张卡不能占两个槽"的既有护栏保证（`PassesSlotExtras`）。
    /// </summary>
    public static class XQ020_linghuntongdao_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ020_linghuntongdao", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ020_1_MoveAllCountersToAnotherCard",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,     // 卡文「行动：」（行动阶段主动打出）
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },  // 以 TargetSlots 为准
                TargetSlots = new Array<TargetSlot>
                {
                    // 槽 0：源（角色或附属，不限敌我——卡文写"角色或附属"，没写阵营）
                    new TargetSlot
                    {
                        Label = "目标角色或附属",
                        Hint = "其上的所有指示物标志将被移走",
                        Optional = false,
                        Spec = new TargetSpec
                        {
                            Kind = TargetKind.Character,
                            KindAlt = TargetKind.Attachment,
                            NeedsSelection = true,
                        },
                    },
                    // 槽 1：目的地（须与槽 0 同一控制者；只作参照，不单独执行动作）
                    new TargetSlot
                    {
                        Label = "另一个由相同玩家操控的角色或附属",
                        Hint = "接收获移来的全部指示物标志",
                        Optional = false,
                        ReferenceOnly = true,
                        SameControllerAsSlot = 0,
                        Spec = new TargetSpec
                        {
                            Kind = TargetKind.Character,
                            KindAlt = TargetKind.Attachment,
                            NeedsSelection = true,
                        },
                    },
                },
                MinChosenSlots = 2,                    // 源与目的地都必须选
                Actions = new Array<EffectAction>
                {
                    // 来源＝本次动作的 target（槽 0）；目的＝第 2 个卡槽（槽 1）
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveAllCounters,
                        Args = new Array<string> { "目标", "2" },
                    },
                },
                Duration = "瞬时",
                CardText = "行动：将目标角色或附属上的所有指示物标志，" +
                           "移动到另一个由相同玩家操控的目标角色或附属上。",
                FaqNote = "两槽必须由**同一玩家**操控（与施术者无关）；同类别标志在目的卡上**累加**；" +
                          "源卡身上没有标志时动作不产生效果。",
            });
        }
    }
}
