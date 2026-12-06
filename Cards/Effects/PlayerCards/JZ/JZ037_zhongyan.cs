using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ037 终焉 效果（事务 / 灾难，`Cost = 9`，鸣钟教派）。
    /// 卡文：行动：消灭所有角色、暗藏者和附属，毁灭所有地区。
    ///
    /// 判读（《卡文落地十问》）：
    ///  · 第 1 问：事务卡（`CategoryFlag = 2`）⇒ `Timing = OnSorceryCast`，打出即结算、完即入墓地；
    ///  · 第 3 问：「行动：」＝**卡自身的行动，不是"行动阶段限定"**——本卡是事务卡，按打出时机结算，
    ///    不写 `ActivateWindow`（写 `OnSorceryCast` 的事务卡没有激活窗口这道概念）；
    ///  · 第 4 问：**不取目标**——"所有"是集合词，`Target.NeedsSelection = false`；
    ///  · 第 7 问：两个动作之间**没有"然后"**（卡文用逗号并列）⇒ 两条都是**独立动作**，
    ///    任一失败不阻断另一条（`ThenDependent` 保持缺省 false）。
    ///
    /// 两个动作各走一个原语：
    ///  · `DestroyAll{"角色和附属","任意"}`——**新增动词**（2026-11-10）。与 `DestroyAllWithCostAtMost` 的
    ///    唯一差别＝不按印刷费用筛；「暗藏者」是翻面的角色卡（`CategoryFlag` 仍是 Character）⇒ 天然含在内，
    ///    集合口径＝争夺区角色 ∪ 附属区（含争夺区上 `IsAttached` 的卡），与 `DestroyWithMinCounters` 同源；
    ///  · `DestroyArea{"所有"}`——既有动词，对场上**所有**地区各放一个毁灭标志（每地区至多 1 个；
    ///    已有标志的地区本次**不增加**，实际**新**毁灭数记入动作结果）。
    /// </summary>
    public static class JZ037_zhongyan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ037_zhongyan", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ037_1_DestroyAllThenAllAreas",
                CardText = "行动：消灭所有角色、暗藏者和附属，毁灭所有地区。",
                Timing = EffectTiming.OnSorceryCast,
                Forced = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // ① 消灭所有角色、暗藏者和附属（全场、不限敌我）
                    new EffectAction
                    {
                        Verb = ActionVerb.DestroyAll,
                        Args = new Array<string> { "角色和附属", "任意" },
                    },
                    // ② 毁灭所有地区（并列，不是"然后"⇒ 不置 ThenDependent）
                    new EffectAction
                    {
                        Verb = ActionVerb.DestroyArea,
                        Args = new Array<string> { "所有" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "消灭场上所有角色（含暗藏者，暗藏者是翻面的角色）与所有附属 → 随后给每个地区各放一个毁灭标志。"
                        + "两段是并列的两个动作：前一段即使一张都没消灭，第二段照样毁灭所有地区。",
            });
        }
    }
}
