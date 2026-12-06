using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM014 执行部特遣组（角色 / 人类·猎手 / 费用 3 / 防御 1 / 猎魔人）。
    ///
    /// 卡文：**持续：若本方秘社为 S．P．T．执行部，或本方分数少于敌方，
    ///        则执行部特遣组获得 +1 防御力，杀伤 1 和撤回。
    ///        持续：若你赢得执行部特遣组所参与的战斗对抗，你可以不造成战斗伤害，
    ///        改为消灭本地区的目标暗藏者。**
    ///
    /// 本批落地 ①（2026-11-30）：
    ///  · 条件是**两条 OR**：`Condition.Predicate = "秘社是|S．P．T执行部||分数少于对手"`。
    ///    - `秘社是` 的参数取 `.tres` 的**卡名原文**（`MSJC011_SPTzhixingbu.tres` → 「S．P．T执行部」，
    ///      卡面排版写作「S．P．T．执行部」多了一个点，判定必须用数据里的真实卡名）；
    ///    - `分数少于对手` 是本批新增谓词：比较 `PlayerManager.GetScoreTotal`（计分区实时求和，
    ///      与胜负检查同一份分数）；控制者/PlayerManager 缺失 ⇒ **不满足**（fail-closed）。
    ///  · 授予三条：`Attribute=防御 +1`、`Attribute=杀伤 1`（战斗获胜时可分配伤害 +1，
    ///    见 `CombatManager` 的求和）、`Keyword=撤回`（地区被赢取时回手而非牌库底，`AreaManager` 消费）。
    ///  · 这是**持续**效果 ⇒ `Timing = Continuous` ＋ `Scope = AreaZone`；前提实时求值
    ///    （秘社转面/分数变化/离场都会立刻改变授予，不需要卡脚本自己挂）。
    ///
    /// 本批落地 ②（2026-12-01，用户 2026-11-30 选定方案＝"伤害分配前的可选替代窗"）：
    ///  · `Timing = ContinuousDirect` ＋ 新 `ContinuousDirectKind.CombatWonBeforeDamage`：
    ///    触点＝`CombatManager.ResolveStrengthDamageAsync` 在**分配伤害之前**调用
    ///    `EffectEngine.RunCombatDamageReplacementAsync`，答"是"⇒ 本次伤害**不落地**，改为消灭目标暗藏者。
    ///  · 条件用既有谓词 `WinnerIsSelfInSameAreaWithSelfParticipating`
    ///    （控制者＝获胜方 ∧ 本卡在该地区 ∧ **未横置**＝真的参战）；
    ///  · 目标 `TargetKind.Covert`（`AreaZone` ＋ `IsCovert`），动作 `Destroy`（走死亡统一出口，照常广播 `OnCardDied`）；
    ///  · 「你可以」⇒ `Forced` 保持 false（默认值），无网关/取消 ⇒ 不替代、照常分配伤害。
    /// </summary>
    public static class WM014_zhixingbuteqianzu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM014_zhixingbuteqianzu", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 秘社为 S．P．T 执行部 **或** 本方分数少于敌方 ⇒ +1 防御力、杀伤 1、撤回
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM014_1_BuffIfSptOrBehindOnScore",
                CardText = "持续：若本方秘社为S．P．T．执行部，或本方分数少于敌方，"
                         + "则执行部特遣组获得+1防御力，杀伤1和撤回。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                // ⚠ **持续授予的门禁只认 `PrereqSpec`**（`EvaluatePrereq`），写 `Condition` 完全不生效
                // （实测：写成 Condition 时无条件加成了三条，前置断言直接把这条错抓出来）。
                // 「或」用 `AnyOf`（NP53 的组合前提），空数组＝fail-closed。
                PrereqSpec = new ContinuousPrereqSpec
                {
                    AnyOf = new Array<ContinuousPrereqSpec>
                    {
                        new ContinuousPrereqSpec { Kind = PrereqKind.CouncilName, Param = "S．P．T执行部" },
                        new ContinuousPrereqSpec { Kind = PrereqKind.ScoreBelowOpponent },
                    },
                },
                ContinuousPrereq = "本方秘社为 S．P．T 执行部，或本方分数少于敌方",
                ContinuousEffect = "+1 防御力、杀伤 1、撤回",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Attribute", Value = "防御", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "杀伤", Amount = 1 },
                    new EffectGrant { Kind = "Keyword", Value = "撤回", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "两条前提是**或**关系：秘社不是执行部时，只要分数落后同样成立；分数追平/反超、"
                        + "或秘社被替换 ⇒ 三条授予立刻撤销（实时求值，无残留）。"
                        + "「撤回」是关键词（地区被赢取时回手），不是属性。",
            });

            // ② 持续：赢得**本卡参与**的战斗对抗 ⇒ 可以不造成战斗伤害，改为消灭本地区目标暗藏者
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM014_2_ReplaceCombatDamageWithDestroyCovert",
                CardText = "持续：若你赢得执行部特遣组所参与的战斗对抗，你可以不造成战斗伤害，"
                         + "改为消灭本地区的目标暗藏者。",
                Timing = EffectTiming.ContinuousDirect,
                DirectKind = ContinuousDirectKind.CombatWonBeforeDamage,
                Scope = ZoneScope.AreaZone,
                // 「你赢得本卡**所参与**的战斗对抗」＝控制者＝获胜方 ∧ 本卡在该地区 ∧ 未横置（真的出了战力）。
                // 判据复用既有谓词（内部走 `CombatManager.ParticipatedInCombat`），不另写近似。
                Condition = new EffectCondition { Predicate = "WinnerIsSelfInSameAreaWithSelfParticipating" },
                DirectAskPrompt = "执行部特遣组：本次战斗对抗可以**不造成战斗伤害**，"
                                + "改为消灭本地区的目标暗藏者 —— 是否发动？",
                Target = new TargetSpec
                {
                    Kind = TargetKind.Covert,
                    NeedsSelection = true,   // 候选由 `RunCombatDamageReplacementAsync` 直接枚举并锁定
                },
                Actions = new Array<EffectAction>
                {
                    // 「消灭」走死亡统一出口：照常进墓地、照常广播 `OnCardDied`（不是移出游戏）
                    new EffectAction { Verb = ActionVerb.Destroy },
                },
                Duration = "瞬时",
                FaqNote = "替代式：答「是」⇒ 本次战斗**一点伤害都不分配**（创伤/护卫一并跳过），"
                        + "改为消灭本地区一个暗藏者；答「否」⇒ 照常分配伤害。"
                        + "本地区没有暗藏者、或败方在本地区没有可承伤目标时**不会询问**（照常分配）。",
            });
        }
    }
}
