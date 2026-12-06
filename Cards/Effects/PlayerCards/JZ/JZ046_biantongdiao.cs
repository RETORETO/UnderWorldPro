using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ046 狴犴铜雕 效果（附属）。
    /// 卡文：**结附于目标地区** 行动，横置：**检视**本地区的目标暗藏者，
    ///       **若该暗藏者的正面是罪犯类别**，则将其横置，并在其上放置一个锁定标志。
    ///
    /// 逐条（《卡文落地十问》）：
    ///  · 结附目标 ＝ `TargetRule.Make(TargetKind.Area)`（"结附于目标地区"，与 JZ075/JZ040 同款）；
    ///  · 激活 ＝ `AttachmentActivated` + `ActivateWindow="行动"` + `ActivateCondition="横置本角色"`
    ///    （横置本附属是代价，卡文无"行动N"⇒ 不收费用）；
    ///  · 目标 ＝ `TargetKind.Covert` ＋ `IsLocalZone`（"**本地区**的目标**暗藏者**"；
    ///    暗藏者必须写 `Covert` 而不是 `Character`：`MapInstanceToTargetKind` 先判 `IsCovert`）；
    ///  · 「**检视**」＝ `Inspect{"目标"}`（私密查看，只有控制者看得到）；
    ///  · 「**若**该暗藏者的正面是罪犯类别，**则**…」＝**动作级条件**（`RequirePredicate`），
    ///    不是效果门禁：检视本身**无条件发生**（那是本能力的信息收益），横置与放标志才受条件约束。
    ///    ⚠ 若写成 `Condition.Predicate`（效果门禁）会在**收集阶段**求值 ⇒ 条件不成立时整条触发被丢弃，
    ///    连"检视"都做不到（JC004 踩过的坑）；
    ///  · 「正面是罪犯类别」＝谓词 `目标具有类别` ＋ `Param="罪犯"`：暗藏者是**翻面的角色卡**，
    ///    实例的当前子类别仍是其正面印刷类别（翻面不清子类别，见 `CardInstance.SetCovert`），
    ///    故该谓词读到的就是"正面类别"；这也正是"检视"能成立的前提（否则无从判断）。
    /// </summary>
    public static class JZ046_biantongdiao_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ046_biantongdiao", Build);

        private static void Build(PlayerCardData data)
        {
            // 结附目标＝任意地区
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Area),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ046_1_InspectCovertThenMaybeTapAndLock",
                CardText = "结附于目标地区 行动，横置：检视本地区的目标暗藏者，若该暗藏者的正面是罪犯类别，" +
                           "则将其横置，并在其上放置一个锁定标志。",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",       // 横置本附属（代价）
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Covert,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.LocalZone },
                },
                Actions = new Array<EffectAction>
                {
                    // 「检视」无条件：这是本能力的信息收益
                    new EffectAction
                    {
                        Verb = ActionVerb.Inspect,
                        PauseForConfirm = true,
                        Args = new Array<string> { "目标" },
                    },
                    // 「若正面是罪犯类别，则横置…」：动作级条件（不满足就跳过，不影响检视）
                    new EffectAction
                    {
                        Verb = ActionVerb.Tap,
                        ThenDependent = true,
                        Args = new Array<string> { "目标" },
                        RequirePredicate = "目标具有类别",
                        RequireParam = "罪犯",
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        ThenDependent = true,
                        Args = new Array<string> { "锁定标志", "1", "目标" },
                        RequirePredicate = "目标具有类别",
                        RequireParam = "罪犯",
                    },
                },
                Duration = "瞬时",
                FaqNote = "横置本附属发动；先检视目标暗藏者（只有你看到），" +
                          "若其正面属「罪犯」类别则把它横置并放一个锁定标志，否则只完成检视。",
            });
        }
    }
}
