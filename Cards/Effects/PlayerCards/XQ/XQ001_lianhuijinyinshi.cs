using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ001 联会禁音使 效果（角色，人类/法师，帷幕守望，费用 3）。
    /// 卡文：**持续：只要联会禁音使未横置，所有本地区的角色不能发动触发能力和行动能力。**
    ///
    /// 实现（零新原语，`StaticKind.AbilityLockInArea` 已在 XQ 批2 落地）：
    ///  · 时机 ＝ `Static`（静止/禁止效果，不入堆叠、不授出能力）；
    ///  · 前提 ＝ `PrereqSpec{Kind=SelfUntapped}` —— 卡文"只要…**未横置**"：
    ///    横置即自动撤销登记、竖置自动恢复（与 JC057 / JC099 同款，走 `ReevaluatePrereqs` 重判）；
    ///  · 声明 ＝ `StaticEffect{Kind=AbilityLockInArea, Param="触发,行动"}` —— **两种能力都封**
    ///    （卡文"触发能力**和**行动能力"；`Param` 为空也等于全封，但显式写出来便于日志与审计）；
    ///  · 生效范围 ＝ `Scope=AreaZone` ＋ 查询时按**来源卡当前所在地区**实时匹配 ⇒ 禁音使换区自动跟随，
    ///    离场/横置自动解除（登记表只记来源卡 UID，不存地区快照）。
    ///
    /// 消费点（已在批2 接线，本卡只是把声明接上）：
    ///  · `ActivateEligibility`（"行动"）—— 被封锁的角色**不生成激活候选**（不是点了才失败）；
    ///  · `TriggerRegistry`（"触发"）—— 被封锁的卡**根本不入堆叠**（"发动不了"≠"发动了没效果"）。
    ///  · 只封**争夺区正面角色**：暗藏者没有正面能力框（卡文"角色"不含暗藏者），
    ///    附属/秘社卡也不在范围内（`IsAbilityLocked` 里按 `CategoryFlag == Character` 收口）。
    /// </summary>
    public static class XQ001_lianhuijinyinshi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ001_lianhuijinyinshi", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ001_1_SilenceLocalCharacterAbilities",
                // ⚠ 必须是 `Continuous`（不是 `Static`）：`SetStaticRuleRegistrations`（登记表链路，
                //    `AbilityLockInArea` 走这里）只在 `RegisterPersistent` 的 **Continuous 分支**被调用；
                //    `Static` 分支只做 `card.AddStaticFlag(...)`，登记表根本不会被填 ⇒ 封锁恒不生效。
                //    与 `SkipAreaCombat`（JC098）/ `ExcludeCovertPower`（JC023）同款：都是 Continuous + StaticEffects。
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.SelfUntapped },   // "只要…未横置"
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.AbilityLockInArea, Param = "触发,行动" },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "未横置时，本地区**所有角色**（含对手的、也含它自己）都不能发动触发能力与行动能力；"
                        + "横置即失效、竖置即恢复。暗藏者不是「角色」，不受影响。",
            });
        }
    }
}
