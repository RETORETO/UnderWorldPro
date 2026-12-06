using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ019 阿卡迪亚之桥 效果（事务 / 仙灵·法术，`Cost = 1`，仙灵）。
    /// 卡文：行动：将目标本方角色移动到目标地区，然后若该角色是仙灵，则其获得［黑刀］直到回合结束。
    ///
    /// 判读（《卡文落地十问》）：
    ///  · 第 1/3 问：事务卡 ⇒ `Timing = OnSorceryCast`（打出即结算），不写 `ActivateWindow`；
    ///  · 第 4 问：**双目标**——
    ///      · 卡文"目标**本方角色**" ⇒ `Target{Kind=Character, Restrictions=[Friendly], NeedsSelection=true}`；
    ///      · 卡文"目标**地区**"（移动落点）⇒ `NeedsAreaTarget = true`（入堆叠时锁定，
    ///        随 `StackEntry.TargetAreaId` 下发；`Move` 的落点即 `targetAreaId`）。
    ///    ⚠ 卡文**没有**"另一个地区/相邻地区"这类限制 ⇒ **不写** `AreaTargetExcludesCardArea`
    ///    （FAQ 级"不能原地移动"是别的卡的卡文限定，这里不擅自加）；
    ///  · 第 7 问：「…，**然后若**该角色是仙灵，**则**其获得［黑刀］」＝"然后"＋动作级条件：
    ///    `RequirePredicate = "目标具有类别"` / `RequireParam = "仙灵"`（读**实例当前类别**，
    ///    含运行期授予），不满足则**跳过该动作**、不影响移动。
    ///    用动作级条件而不是 `BranchPredicate` 的效果级二选一，是为了让 `Move` 只写一次
    ///    （写成效果级分支就得在 `Actions` 与 `ElseBranch` 各写一遍移动，日后必漂移）；
    ///  · 授予的时效＝`Duration = "直到回合结束"`（时效修正栈在回合结束时自动还原，JC008 同款）。
    /// </summary>
    public static class JZ019_akadiyazhiqiao_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ019_akadiyazhiqiao", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ019_1_MoveFriendlyThenBlackBlade",
                CardText = "行动：将目标本方角色移动到目标地区，然后若该角色是仙灵，则其获得［黑刀］直到回合结束。",
                Timing = EffectTiming.OnSorceryCast,
                Forced = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
                NeedsAreaTarget = true,          // "目标地区"＝移动落点
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Move,
                        Args = new Array<string> { "目标" },   // 落点＝本次结算的 targetAreaId
                    },
                    // 卡文"**然后若**该角色是仙灵"：动作级条件，不满足就跳过本动作
                    new EffectAction
                    {
                        Verb = ActionVerb.Gain,
                        Args = new Array<string> { "黑刀", "1", "目标" },
                        RequirePredicate = "目标具有类别",
                        RequireParam = "仙灵",
                        ThenDependent = true,
                    },
                },
                Duration = "直到回合结束",
                FaqNote = "把本方一个角色移到**选定地区**（可以是它当前所在地区）；"
                        + "若它**当前类别**含『仙灵』，再获得［黑刀］直到回合结束。",
            });
        }
    }
}
