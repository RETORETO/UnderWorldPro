using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ007 切尔诺贝利 —— 地区卡"赢取触发"效果（赢取流程第5步，赢取者可选是否发动）。
    ///
    /// 卡文（赢取触发）：赢取切尔诺贝利时，对**全场所有角色**各造成 1 点伤害。
    ///
    /// 实现：赢取者选择发动后，逐条结算 EffectDataList。本卡仅一条效果：
    ///  · 群体目标 `MassMode.AllInArea` + `AllAreas=true` ⇒ 跨全部地区的角色集合；
    ///  · 动作 `DealDamage{"1"}` 对集合内每个角色各造成 1 点伤害（一次结算内全部完成，原子连接）。
    /// 注：引擎硬约束——印刷无防御的卡与暗藏者不受伤害，故这两类不参与实际结算。
    /// </summary>
    public static class DQ007_qieernuobeili_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ007_qieernuobeili", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ007_A_WinTriggerDamage",
                Timing = EffectTiming.AreaWinTrigger,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,           // "所有角色"（不含暗藏者）
                    MassMode = MassMode.AllInArea,
                    AllAreas = true,                        // 跨全部地区（全场）
                    NeedsSelection = false,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.DealDamage, Args = new Array<string> { "1" } },
                },
                Duration = "瞬时",
                FaqNote = "赢取切尔诺贝利：对全场所有角色各造成 1 点伤害（无防御角色与暗藏者按引擎约束不受伤害）。",
            });
        }
    }
}
