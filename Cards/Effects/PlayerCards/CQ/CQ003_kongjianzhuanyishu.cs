using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ003 空间转移术 效果（事务卡，费用 1 ＋ 黄忠诚 1；法术/空间；帷幕守望）。
    /// 卡文：**额外费用：你可以横置一个本方法师角色。**
    ///        **行动：将目标敌方角色移动至另一个地区。若你已支付额外费用，横置该角色。**
    ///
    /// ① 额外费用＝`ExtraCostSpec{Kind=TapOneSubCategory, TapSubCategory="法师", Mandatory=false}`：
    ///    **可选**（"你可以"）、**恰好一个**、**一分钱都不减**。三者都与 LC008 的
    ///    `TapAnySubCategory`（横置任意数量、每个减 1）不同，故**不复用**那个 Kind —— 复用就等于
    ///    在"每横置一个减 1"的分支里塞一条"减 0"的旁路，日后改其中一个必然带歪另一个。
    ///
    /// ② 行动＝`TargetSlots`（JC021 狭路相逢同型，唯一与"移动到另一个地区"配套的既有形态）：
    ///    · 槽 0「目标地区」（`Kind=Area`，必选）⇒ 其值成为 `targetAreaId`；
    ///    · 槽 1「目标敌方角色」（`Enemy`，必选，`ExcludeInChosenArea=true`）⇒ **不能原地移动**
    ///      由"已在目标地区的角色不进候选"实现（与 JC021 同一字段、同一实现，不另造判据）。
    ///    · 动作 `Move{"目标"}` 的目的地缺省取 `targetAreaId`（`EffectEngine` 的 Move 分支）。
    ///
    /// ③ 分支＝`Condition.BranchPredicate="已支付额外费用"`：满足读 `CardInstance.ExtraCostPaid`
    ///    （由 `TurnManager.PlayCard` 在**入栈之后**写入 —— 写在支付阶段会被入栈时的
    ///    `ResetToBaseState` 清掉，这是本条的**唯一实现陷阱**）。
    ///    `Actions`＝[移动, 横置目标]，`ElseBranch`＝[移动]。
    ///
    /// 判读记录（何时可能改）：
    ///    · 「另一个地区」按"排除目标当前所在地区"落地，**不是**"相邻地区"——卡文没有"相邻"二字，
    ///      同族的 JC021 / JZ004 / JC117 也都不限相邻。
    ///    · 「本方法师角色」＝本方、场上、**未横置**、子类别含「法师」。
    ///      "未横置"来自"横置它作为费用"的语义本身（已横置的不能再横置），沿用
    ///      `GetExtraCostTapCandidates` 的既有判据（LC008 同源），不另写一套。
    /// </summary>
    public static class CQ003_kongjianzhuanyishu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ003_kongjianzhuanyishu", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 额外费用：可横置一个本方法师角色（不减费，只解锁后半句）
            data.ExtraCost = new ExtraCostSpec
            {
                Kind = ExtraCostKind.TapOneSubCategory,
                TapSubCategory = "法师",
                Mandatory = false,   // 「你可以」⇒ 不横置也能打出
            };

            // ② 行动：移动到另一个地区；（已付额外费用）再横置该角色
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ003_1_MoveEnemyToOtherArea",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,   // 卡文前缀「行动：」＝行动档，不是快速行动
                Condition = new EffectCondition
                {
                    Predicate = "Always",
                    BranchPredicate = "已支付额外费用",
                    // 「若你已支付额外费用，横置该角色」的否则分支＝只移动、不横置
                    ElseBranch = new Array<EffectAction>
                    {
                        new EffectAction { Verb = ActionVerb.Move, Args = new Array<string> { "目标" } },
                    },
                },
                // 走 TargetSlots，旧单目标通道不介入（与 JC021 同一写法）
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                TargetSlots = new Array<TargetSlot>
                {
                    new TargetSlot
                    {
                        Label = "目标地区",
                        Hint = "将该敌方角色移动到该地区",
                        Optional = false,
                        Spec = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
                    },
                    new TargetSlot
                    {
                        Label = "目标敌方角色",
                        Optional = false,
                        // 「移动至**另一个**地区」⇒ 已在目标地区内的角色不进候选（不能原地移动）
                        ExcludeInChosenArea = true,
                        Spec = new TargetSpec
                        {
                            Kind = TargetKind.Character,
                            NeedsSelection = true,
                            Restrictions = new Array<TargetRestriction> { TargetRestriction.Enemy },
                        },
                    },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Move, Args = new Array<string> { "目标" } },
                    new EffectAction { Verb = ActionVerb.Tap, Args = new Array<string> { "目标" } },
                },
                Duration = "瞬时",
                CardText = "额外费用：你可以横置一个本方法师角色。 行动：将目标敌方角色移动至另一个地区。若你已支付额外费用，横置该角色。",
                FaqNote = "先选目标地区、再选目标敌方角色（已在目标地区的角色不在候选内 ⇒ 不能原地移动）。"
                        + "额外费用是**可选**的：不横置本方法师角色也能打出，只是不会横置被移动的角色。"
                        + "额外费用**不减费**，与 LC008「每横置一个僧侣减 1 费」是两条不同的规则。",
            });
        }
    }
}
