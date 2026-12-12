using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ013 迷梦窃贼 效果（角色 / 人类·盗贼，`Cost = 3`）。
    /// 卡文：**触发：当敌方玩家赢得本地区的调查对抗时，你抓一张牌。**
    ///
    /// · 时机 ＝ `OnInvestigationWon`（发点 `TriggerEmitPoints.OnInvestigationWon`：
    ///   `TriggeringPlayerId`＝获胜方、`TargetAreaId`＝获胜地区、`SourceCard` 为 null ⇒ 全场旁观扫描）；
    /// · 条件 ＝ 谓词 `WinnerIsEnemyInSameArea`（本批新增）：**敌方**获胜 ∧ 获胜地区 == 本卡所在地区。
    ///   为什么必须具备这两半：只用 `WinnerInSameArea` 会把"**本方**在自己地区赢调查"也算进来。
    ///   原语侧与 `WinnerIsSelfInSameArea` 互补，控制者一律用**有效控制者**（附属的 `ControllerId` 可能是 0）。
    /// · 条件只在收集触发时检查，`Draw{"1","自己"}` 由原触发席抓牌。
    /// · `Forced=false`：卡文只写"触发："，未写"强制/必须" ⇒ 可放弃。
    /// </summary>
    public static class JZ013_mimengqiezei_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ013_mimengqiezei", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ013_1_DrawWhenEnemyWinsInvestigationHere",
                CardText = "触发：当敌方玩家赢得本地区的调查对抗时，你抓一张牌。",
                Timing = EffectTiming.OnInvestigationWon,
                Forced = false,
                Condition = new EffectCondition { Predicate = "WinnerIsEnemyInSameArea", PredicateAtTriggerOnly = true },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1", "自己" } },
                },
                Duration = "瞬时",
                FaqNote = "对手在本卡所在地区赢下调查对抗时触发；结算由原触发玩家抓一张牌。",
            });
        }
    }
}
