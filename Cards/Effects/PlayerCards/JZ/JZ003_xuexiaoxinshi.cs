using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ003 雪鸮信使 效果（角色 / 鸟·魔宠，`Cost = 1`，帷幕守望）。
    /// 卡文：不能被装备结附 进场触发：预测1。 触发：每当一个敌方非人类角色进入本地区时，
    ///       你可以支付1，然后令雪鸮信使闪烁。
    ///
    /// 判读（《卡文落地十问》）：
    ///  · 第 2 问：**不能被装备结附**＝静止规则 `KeywordEffects.CannotBeAttached()`（`Timing = Static`）；
    ///  · 第 3 问：三条写法分别对应三个时机——
    ///      · 「进场触发：预测1」＝`EnterTrigger` + `Predict{1}`（检视牌库顶 1 张，任意数量置顶/底）；
    ///      · 「触发：每当一个**敌方非人类角色进入本地区**时」＝**旁观进场触发** `EnterTriggerOther`
    ///        （事件卡＝"进场的那个角色"，不是本卡自己），条件是三件同时成立：
    ///        `EventCardFilter = "类别:角色;!子类别:人类"`（`!` 段取反＝非人类）、
    ///        `EventCardRelation = "敌方"`（天然排除自身）、`EventCardSameAreaAsSelf = true`（本地区）——
    ///        与 LC002 同一套写法；
    ///  · 第 6 问：「你**可以支付1**，然后…」＝**发动时**的可选固定费用 `OptionalPayCost = 1`
    ///    （取完目标、入堆叠前问一次；不支付⇒整条触发不入堆叠），**不是**结算时的 `PayOptional`；
    ///  · 第 7 问：「支付1，**然后**令…闪烁」——支付是**入堆叠之前**的一次二选一，
    ///    因此「然后」在这里由 `OptionalPayCost` 天然实现（不付就没这条触发），不写 `ThenDependent`；
    ///  · 动作＝`Flicker`（**闪烁**，2026-11-10 新原语：潜伏→立刻现身，两步都在同一次结算内发生）。
    ///    缺省目标＝来源自身（卡文写的就是"令**雪鸮信使**闪烁"，没有"目标"字样）。
    /// </summary>
    public static class JZ003_xuexiaoxinshi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ003_xuexiaoxinshi", Build);

        private static void Build(PlayerCardData data)
        {
            var noAttach = KeywordEffects.CannotBeAttached();
            noAttach.EffectId = "JZ003_K_CannotBeAttached";
            data.EffectDataList.Add(noAttach);

            // ① 进场触发：预测1
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ003_1_EnterPredict1",
                CardText = "进场触发：预测1。",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Predict,
                        Args = new Array<string> { "1" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "进场时检视牌库顶 1 张，任意数量置于牌库顶或牌库底。",
            });

            // ② 旁观进场触发：敌方非人类角色进入本地区 → 可支付1 → 令本卡闪烁
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ003_2_EnemyNonHumanEntersPayFlicker",
                CardText = "触发：每当一个敌方非人类角色进入本地区时，你可以支付1，然后令雪鸮信使闪烁。",
                Timing = EffectTiming.EnterTriggerOther,
                ObserveCrossAreaMove = true,
                EventCardFilter = "类别:角色;!子类别:人类",   // 角色 + 非人类（`!` 段取反）
                EventCardRelation = "敌方",                  // 敌方（同时天然排除自身）
                EventCardSameAreaAsSelf = true,              // 进入**本地区**
                OptionalPayCost = 1,                         // "你可以支付1"＝发动时的可选固定费用
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // 闪烁自身（Flicker 缺省目标＝来源）
                    new EffectAction { Verb = ActionVerb.Flicker, RequireSourceVersionUnchanged = true },
                },
                Duration = "瞬时",
                FaqNote = "敌方**非人类**角色进入本卡所在地区时，可支付 1 费令本卡闪烁"
                        + "（潜伏→立刻现身：照常触发潜伏/现身两个时机、附属被消灭、指示物与临时修正刷新，横置状态保留）。",
            });
        }
    }
}
