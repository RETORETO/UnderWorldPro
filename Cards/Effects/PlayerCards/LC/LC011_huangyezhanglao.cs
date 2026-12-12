using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC011 荒野长老 效果（角色，费用 4，防 2）。
    /// 卡文：**触发：当你赢得荒野长老所参与的调查对抗后，略过本地区的战斗对抗步骤。
    ///       持续：若荒野长老位于黄昏地区，则其获得屏障。**
    ///
    /// 第 1 条（**零新原语**，照 JC072/JC118 的现成口径）：
    ///  · 「当你赢得荒野长老**所参与**的调查对抗后」＝ `OnInvestigationWon`
    ///    ＋ 谓词 `WinnerIsSelfInSameAreaWithSelfParticipating`
    ///    （本卡在争夺区 ＋ 属获胜方 ＋ **未横置**＝真的参与了该次对抗，见 `ParticipatedInCombat`）。
    ///  · 「略过**本地区**的战斗对抗步骤」＝ `SkipAreaCombat{"战斗"}` ——
    ///    **本回合**时效（`TimedMod{Kind="AreaCombatSkip"}`，回合结束出栈），落点取调查获胜地区。
    ///    ⚠ 这里**不是** `StaticKind.SkipAreaCombat`（那是持续型、在场期间永远跳）——
    ///    卡文是"这一次赢得之后跳过"，一次性，用动作版才对。
    ///
    /// 第 2 条（**一个纯加小前提**）：
    ///  · 「若荒野长老位于**黄昏地区**」＝ `PrereqSpec{ Kind = AreaHasSubCategory, Param = "黄昏" }`
    ///    （**本批新增 PrereqKind**，判定复用现成的 `AreaManager.AreaHasSubCategory`）；
    ///    「黄昏」是**地区卡**的子类别（如 `TK002 黄昏界域` 的 `SubCategories = ["黄昏","异界"]`）。
    ///  · 「则其获得屏障」＝ `ContinuousGrants{ Keyword:屏障 }`（**授予给自身**，故不开 `IsAura`）。
    ///    前提随地区移动自动重算（`ReevaluatePrereqs` 在卡移动后触发）⇒ 走进黄昏地区即获得，离开即失去。
    /// </summary>
    public static class LC011_huangyezhanglao_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC011_huangyezhanglao", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 赢得其参与的调查对抗 ⇒ 本回合本地区略过战斗对抗步骤
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC011_1_SkipCombatAfterInvestigationWon",
                Timing = EffectTiming.OnInvestigationWon,
                Condition = new EffectCondition
                {
                    Predicate = "WinnerIsSelfInSameAreaWithSelfParticipating",
                    PredicateAtTriggerOnly = true,
                },
                // 调查结算时确认参与资格，入栈后由获胜事件保留地区。
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // 只跳战斗那一步（调查对抗刚打完、势力对抗不受影响）
                    new EffectAction { Verb = ActionVerb.SkipAreaCombat, Args = new Array<string> { "战斗" } },
                },
                Forced = false,
                Duration = "直到回合结束",
                CardText = "触发：当你赢得荒野长老所参与的调查对抗后，略过本地区的战斗对抗步骤。",
                FaqNote = "本回合该地区的战斗对抗步骤不结算对抗（仍给优先权窗口）；横置的荒野长老不提供能力值 ⇒ 不算参与。",
            });

            // ② 位于黄昏地区 ⇒ 获得屏障
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC011_2_BarrierInDuskArea",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "位于黄昏地区",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.AreaHasSubCategory,
                    Param = "黄昏",
                },
                ContinuousEffect = "若荒野长老位于黄昏地区，则其获得屏障",
                Duration = "常驻",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "屏障", Amount = 1 },
                },
                CardText = "持续：若荒野长老位于黄昏地区，则其获得屏障。",
                FaqNote = "走进黄昏地区即获得屏障，离开即失去（前提随地区变动自动重算）。",
            });
        }
    }
}
