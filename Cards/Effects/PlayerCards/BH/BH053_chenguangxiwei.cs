using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH053 晨光熹微（事务 / 时间 / 中立 / 费用 2）。
    ///
    /// 卡文：**晨光熹微不能被响应。
    ///        快速行动：横置所有暗藏者。本回合中，所有暗藏者不能现身。**
    ///
    /// 落地要点：
    ///  · ① 不能被响应 ＝ `CannotBeRespondedTo = true`（堆叠顶为本卡时锁定双方响应）；
    ///  · ② 快速行动 ＝ `OnSorceryCast` ＋ `PlayTiming.Response`；
    ///  · ③ 动作 1（顺序群体）：`Target{ Kind = TargetKind.Covert, NeedsSelection = false, MassMode = MassMode.AllInArea, AllAreas = true, MassSequential = true }`
    ///    ＋ `ActionVerb.Tap`（`MassInArea = true`）——横置全场双方所有暗藏者（不取目标，无视屏障）；
    ///  · ④ 动作 2：`ActionVerb.BlockAllCovertRevealUntilTurnEnd`——登记本回合全局禁现身时效，
    ///    接入 `EffectEngine.IsRevealBlocked`（同时拦截付费现身与效果现身，不阻止正面角色潜伏），回合末自动清理。
    /// </summary>
    public static class BH053_chenguangxiwei_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH053_chenguangxiwei", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH053_1_UnrespondableTapAndBlockReveal",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,
                CannotBeRespondedTo = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Covert,
                    NeedsSelection = false,
                    MassMode = MassMode.AllInArea,
                    AllAreas = true,
                    MassSequential = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Tap,
                        MassInArea = true,
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.BlockAllCovertRevealUntilTurnEnd,
                    },
                },
                Duration = "直到回合结束",
                CardText = "晨光熹微不能被响应。 快速行动：横置所有暗藏者。本回合中，所有暗藏者不能现身。",
                FaqNote = "打出入堆叠后双方均不能响应；横置全场双方所有暗藏者，且本回合内所有暗藏者不能通过付费或效果现身（不阻止潜伏），回合结束恢复。",
            });
        }
    }
}
